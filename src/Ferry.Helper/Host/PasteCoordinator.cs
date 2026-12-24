using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Ferry.Handoff;
using Ferry.Helper.Jobs;
using Ferry.Helper.Paste;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ferry.Helper.Host;

/// <summary>
/// The paste worker: one STA thread with a message loop, woken by the hook. It is the only thread that finds the
/// paste target, starts the copy window or runs Windows' paste. For each swallowed paste:
/// <list type="number">
/// <item>Queue overflowed, or no target found: notice, and the next Ctrl+V within 5 s goes to Windows.</item>
/// <item>The target has no file-system path (a virtual folder, a zip): Windows' paste.</item>
/// <item>The copy window did not take the job: Windows' paste.</item>
/// <item>The copy window took it: never paste again. After a move, empty the clipboard once the window reports a
/// clean finish (waited for off this thread).</item>
/// </list>
/// If Windows' paste cannot run, the same notice and bypass as step 1.
/// <para>While a press is being handled, <see cref="Busy"/> is set and the hook lets paste keys through to Explorer,
/// so nothing queues up behind a long copy. A press that still waited more than <see cref="MaxQueueAgeMs"/> is
/// dropped (notice and bypass): its target would be looked up now, not as it was at the key press.</para>
/// <para>The hook wakes the worker with a message posted to a message-only window the worker owns. Modal loops
/// (COM waits, Windows' copy dialogs) dispatch window messages, where they would throw away thread messages.</para>
/// </summary>
internal sealed unsafe class PasteCoordinator : IDisposable
{
    /// <summary>How long the "press Ctrl+V again" bypass waits for that press.</summary>
    internal const int BypassMs = 5000;

    /// <summary>A press that waited in the queue longer than this is not run.</summary>
    internal const int MaxQueueAgeMs = 2000;

    private const uint WakeMessage = PInvoke.WM_APP + 1;
    private const uint DropEffectCopy = 1;
    private const uint DropEffectMove = 2;
    private const int ClipboardOpenAttempts = 5;
    private const int ClipboardRetryMs = 50;

    // The launcher's own fallback reasons. Anything else came from the copy window (untrusted text) and is not logged.
    private static readonly string[] KnownReasons =
    [
        "the copy window's path is not a full path",
        "the job could not be sent",
        "the copy window could not be started",
        "the copy window did not answer in time",
        "the copy window closed",
        "the copy window sent a bad reply",
        "the copy window refused the job",
        "the copy window sent an unexpected reply",
        JobLauncher.WindowClosedBeforeGo,
    ];

    private readonly PasteQueue _queue;
    private readonly PasteSwitches _switches;
    private readonly Func<HandoffJob, LaunchResult> _launch;
    private readonly Action _showNotice;
    private readonly HelperLog _log;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private volatile uint _threadId;
    private volatile nint _hwnd;   // the worker's message-only window: the wake target
    private volatile bool _busy;   // read by the hook on every paste key: lock-free
    private bool _draining;        // worker thread only: a wake dispatched inside a modal loop must not nest a drain
    private int _disposed;

    [ThreadStatic] private static PasteCoordinator? t_current; // the coordinator whose window procedure runs on this thread

    /// <param name="showNotice">Shows the "couldn't paste" notice. Must be safe to call from this worker thread.</param>
    public PasteCoordinator(PasteQueue queue, PasteSwitches switches, JobLauncher launcher, Action showNotice, HelperLog log)
        : this(queue, switches, launcher.Launch, showNotice, log)
    {
    }

    /// <summary>Tests: the launch step can be replaced. The other steps are the init properties below.</summary>
    internal PasteCoordinator(PasteQueue queue, PasteSwitches switches, Func<HandoffJob, LaunchResult> launch, Action showNotice, HelperLog log)
    {
        _queue = queue;
        _switches = switches;
        _launch = launch;
        _showNotice = showNotice;
        _log = log;
        // The worker thread starts here, before the init properties above are set, and it is the queue's only reader.
        // Tests must not call Wake (the worker would race Drain for the queue): they drive Drain themselves.
        _thread = new Thread(Run) { IsBackground = true, Name = "Ferry paste worker" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        if (!_ready.Wait(TimeSpan.FromSeconds(5)) || _threadId == 0 || _hwnd == 0)
        {
            Dispose();
            throw new InvalidOperationException("The paste worker could not start.");
        }
    }

    /// <summary>True while the worker handles a press. The hook reads it (volatile, no lock) and then lets paste keys pass.</summary>
    public bool Busy => _busy;

    /// <summary>Tests: the worker's clock, in <see cref="Stopwatch"/> ticks. Production: <see cref="Stopwatch.GetTimestamp"/>.</summary>
    internal Func<long> Now { get; init; } = Stopwatch.GetTimestamp;

    /// <summary>Presses dropped because they waited too long in the queue. Tests read it.</summary>
    internal int StalePresses { get; private set; }

    /// <summary>
    /// True when a press stamped <paramref name="queuedAt"/> is too old to run at <paramref name="now"/> (both
    /// <see cref="Stopwatch"/> ticks). The difference is taken unchecked, so a counter wrap is harmless. A negative
    /// age cannot happen for a real press and is treated as stale.
    /// </summary>
    internal static bool IsStale(long queuedAt, long now, long frequency)
    {
        long age = unchecked(now - queuedAt);
        return age < 0 || age > frequency * MaxQueueAgeMs / 1000;
    }

    /// <summary>Tests: finds the paste target for a request. Production: the shell lookup.</summary>
    internal Func<PasteRequest, PasteTargetHandle?> FindTarget { get; init; } = DefaultFindTarget;

    /// <summary>Tests: the clipboard's current sequence number. Production: the real one.</summary>
    internal Func<uint> ClipboardSequence { get; init; } = PInvoke.GetClipboardSequenceNumber;

    /// <summary>Presses thrown away because an earlier one failed. Tests read it.</summary>
    internal int DiscardedPresses { get; private set; }

    /// <summary>Tests: Windows' own paste (owner window, target, move, expected clipboard sequence). Production: <see cref="StockPaste.Run"/>.</summary>
    internal Func<nint, PasteTargetHandle, bool, uint, bool> RunStockPaste { get; init; } = StockPaste.Run;

    /// <summary>
    /// True when the clipboard should be emptied after a hand-off: a move that the window reported as Completed and
    /// Complete (every item done, no problems), with nothing new copied since the paste.
    /// </summary>
    public static bool ShouldEmptyClipboard(bool move, HandoffReply? completion, uint pastedSequence, uint currentSequence) =>
        move
        && completion is { Kind: HandoffReplyKind.Completed, Complete: true }
        && pastedSequence == currentSequence;

    /// <summary>A cut (move only) or a copy. A clipboard that says both, or neither, is treated as a copy: the safe choice.</summary>
    internal static bool IsMove(uint? dropEffect) =>
        dropEffect is { } e && (e & DropEffectMove) != 0 && (e & DropEffectCopy) == 0;

    /// <summary>A fallback reason that is safe to write to the log: the launcher's own wording, or a placeholder.</summary>
    internal static string ReasonForLog(string? reason) =>
        reason is not null && Array.IndexOf(KnownReasons, reason) >= 0 ? reason : "refused by the copy window";

    /// <summary>Called from the hook: one message posted to the worker's window, no allocation.</summary>
    public void Wake()
    {
        nint hwnd = _hwnd;
        if (hwnd != 0) PInvoke.PostMessage((HWND)hwnd, WakeMessage, default, default);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        uint id = _threadId;
        if (id != 0 && _thread.IsAlive) PInvoke.PostThreadMessage(id, PInvoke.WM_QUIT, default, default);
        _thread.Join(TimeSpan.FromSeconds(7)); // a launch in progress ends within about its ready timeout
    }

    private void Run()
    {
        // A class name of its own for every worker, so a second one (tests) or one started while an old thread winds
        // down cannot collide with it.
        string className = "FerryHelperPasteWorker." + Guid.NewGuid().ToString("N");
        t_current = this;
        HMODULE module = PInvoke.GetModuleHandle((PCWSTR)null);
        bool registered = false;
        HWND hwnd = default;
        try
        {
            fixed (char* name = className)
            {
                try
                {
                    PInvoke.PeekMessage(out _, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE); // create the message queue
                    var wc = new WNDCLASSEXW
                    {
                        cbSize = (uint)sizeof(WNDCLASSEXW),
                        lpfnWndProc = &WndProc,
                        hInstance = module,
                        lpszClassName = name,
                    };
                    registered = PInvoke.RegisterClassEx(in wc) != 0;
                    if (registered)
                    {
                        hwnd = PInvoke.CreateWindowEx(0, name, default, 0, 0, 0, 0, 0, HWND.HWND_MESSAGE, default, module, null);
                    }
                    if (hwnd.IsNull)
                    {
                        _log.Error("paste worker: its window could not be made: error " + Marshal.GetLastPInvokeError());
                        return;
                    }

                    _hwnd = (nint)hwnd.Value;
                    _threadId = PInvoke.GetCurrentThreadId();
                    _ready.Set();

                    while (PInvoke.GetMessage(out MSG msg, default, 0, 0) > 0)
                    {
                        PInvoke.TranslateMessage(in msg);
                        PInvoke.DispatchMessage(in msg); // the wake goes to WndProc, and from there to Drain
                    }
                }
                finally
                {
                    _hwnd = 0;
                    if (!hwnd.IsNull) PInvoke.DestroyWindow(hwnd);
                    if (registered) PInvoke.UnregisterClass(name, module);
                }
            }
        }
        catch (Exception ex)
        {
            _log.Error("paste worker stopped", ex);
        }
        finally
        {
            t_current = null;
            _ready.Set();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        if (msg == WakeMessage)
        {
            try { t_current?.OnWake(); }
            catch (Exception) { /* never let an exception cross into native code */ }
            return default;
        }
        return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    /// <summary>
    /// A wake can be dispatched inside a modal loop while a press is being handled (that is the point of the window:
    /// it is not lost). The drain that is already running picks the new press up when the current one ends, so a
    /// nested wake does nothing. Nothing escapes it: the caller is a window procedure, so an exception is logged here
    /// (type and HRESULT only, no message, so no paths). Internal for tests.
    /// </summary>
    internal void OnWake()
    {
        if (_draining) return;
        _draining = true;
        try
        {
            Drain();
        }
        catch (Exception ex)
        {
            _log.Error("paste worker: unexpected error", ex);
        }
        finally
        {
            _draining = false;
        }
    }

    private static PasteTargetHandle? DefaultFindTarget(PasteRequest request) =>
        request.Kind == ForegroundKind.Desktop
            ? TargetLookup.ForDesktop()
            : TargetLookup.ForExplorer(request.Foreground, request.ActiveTab, request.ExplorerPid);

    /// <summary>Handles every queued request. Runs on the worker; internal so tests can call it directly.</summary>
    internal void Drain()
    {
        while (_queue.TryDequeue(out PasteRequest request))
        {
            long now = Now();
            if (IsStale(request.QueuedAt, now, Stopwatch.Frequency))
            {
                DropStale(in request, now);
                continue;
            }

            _busy = true;
            try
            {
                Handle(in request);
            }
            finally
            {
                _busy = false;
            }
        }

        int dropped = _queue.TakeDropped();
        if (dropped > 0)
        {
            _log.Info($"paste: queue full, {dropped} paste(s) not taken");
            CouldNotPaste();
        }
    }

    /// <summary>
    /// A press that waited too long: its target is not looked up and nothing is pasted. It was swallowed, so the user
    /// gets the notice and the next Ctrl+V goes to Windows, as after any other failure. No path is logged.
    /// </summary>
    private void DropStale(in PasteRequest request, long now)
    {
        StalePresses++;
        _log.Info(string.Create(CultureInfo.InvariantCulture,
            $"paste: press waited {Ms(unchecked(now - request.QueuedAt))} ms in the queue (limit {MaxQueueAgeMs} ms), dropped, notice"));
        CouldNotPaste();
    }

    private void Handle(in PasteRequest request)
    {
        long dequeued = Stopwatch.GetTimestamp();
        ClipboardSnapshot? snapshot = request.Snapshot;
        int items = snapshot?.Paths.Count ?? 0;
        bool move = IsMove(snapshot?.DropEffect);
        string mode = move ? "move" : "copy";
        string decision;
        bool committed = false;

        try
        {
            using PasteTargetHandle? target = FindTarget(request);

            if (snapshot is null || target is null || target.Pidl == 0)
            {
                decision = "target not found, notice";
                CouldNotPaste();
            }
            else if (target.FileSystemPath is null)
            {
                decision = StockPasteOrNotice(request.Foreground, target, snapshot, move, "not a file-system folder");
            }
            else
            {
                var job = new HandoffJob(HandoffCodec.CurrentVersion, Guid.NewGuid(), move ? HandoffMode.Move : HandoffMode.Copy, snapshot.Paths, target.FileSystemPath);
                LaunchResult result = _launch(job);
                if (result.Outcome == LaunchOutcome.Committed)
                {
                    committed = true;
                    decision = "handed to the copy window";
                    if (move) WatchMove(result.Completion, snapshot.Sequence, items);
                }
                else
                {
                    decision = StockPasteOrNotice(request.Foreground, target, snapshot, move, "copy window fell back (" + ReasonForLog(result.Reason) + ")");
                }
            }
        }
        catch (Exception ex)
        {
            // Not expected (every step above reports failure by value). Once committed, never paste again.
            _log.Error("paste: unexpected error", ex);
            decision = committed ? "handed to the copy window (error afterwards)" : "error, notice";
            if (!committed) CouldNotPaste();
        }

        long done = Stopwatch.GetTimestamp();
        _log.Info(string.Create(CultureInfo.InvariantCulture,
            $"paste: {decision}; {mode}, {items} item(s); hook {Us(request.HookTicks)} us, queue wait {Ms(dequeued - request.QueuedAt)} ms, worker {Ms(done - dequeued)} ms, key to decision {Ms(done - request.QueuedAt + request.HookTicks)} ms"));
    }

    private string StockPasteOrNotice(nint owner, PasteTargetHandle target, ClipboardSnapshot snapshot, bool move, string why)
    {
        // Windows' paste reads the live clipboard. If it changed since the key was swallowed, it would paste or move
        // files the user did not ask for with this press: don't.
        if (ClipboardSequence() != snapshot.Sequence)
        {
            CouldNotPaste();
            return why + ", clipboard changed since the key press, notice";
        }
        if (RunStockPaste(owner, target, move, snapshot.Sequence)) return why + ", Windows' paste ran";
        CouldNotPaste();
        return why + ", Windows' paste could not run, notice";
    }

    private void CouldNotPaste()
    {
        _switches.SetBypassOnce(BypassMs);
        try
        {
            _showNotice();
        }
        catch (Exception ex)
        {
            _log.Error("notice could not be shown", ex);
        }

        // The user was told to press Ctrl+V again, and will. Presses already queued behind this one must not run too.
        int discarded = 0;
        while (_queue.TryDequeue(out _)) discarded++;
        if (discarded > 0)
        {
            DiscardedPresses += discarded;
            _log.Info(string.Create(CultureInfo.InvariantCulture, $"paste: {discarded} queued press(es) discarded after a failure"));
        }
    }

    /// <summary>Waits for the window's last reply off the STA thread, then empties the clipboard if the move finished cleanly.</summary>
    private void WatchMove(Task<HandoffReply?> completion, uint pastedSequence, int items)
    {
        completion.ContinueWith(
            t =>
            {
                try
                {
                    HandoffReply? reply = t.IsCompletedSuccessfully ? t.Result : null;
                    bool emptied = EmptyClipboardIf(reply, pastedSequence);
                    _log.Info(string.Create(CultureInfo.InvariantCulture,
                        $"move finished: {items} item(s), {(reply is null ? "no reply" : reply.Complete ? "complete" : "not complete")}, clipboard {(emptied ? "emptied" : "kept")}"));
                }
                catch (Exception ex)
                {
                    _log.Error("move finish check failed", ex);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }

    private static bool EmptyClipboardIf(HandoffReply? reply, uint pastedSequence)
    {
        // Cheap early answer without opening the clipboard.
        if (!ShouldEmptyClipboard(move: true, reply, pastedSequence, PInvoke.GetClipboardSequenceNumber())) return false;

        bool opened = false;
        for (int attempt = 1; attempt <= ClipboardOpenAttempts; attempt++)
        {
            if (PInvoke.OpenClipboard(default)) { opened = true; break; }
            if (attempt < ClipboardOpenAttempts) Thread.Sleep(ClipboardRetryMs);
        }
        if (!opened) return false;
        try
        {
            // Read again while holding the clipboard, so nothing can change between the check and the clear.
            return ShouldEmptyClipboard(move: true, reply, pastedSequence, PInvoke.GetClipboardSequenceNumber())
                && PInvoke.EmptyClipboard();
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
    }

    private static long Ms(long ticks) => ticks * 1000 / Stopwatch.Frequency;

    private static long Us(long ticks) => ticks * 1_000_000 / Stopwatch.Frequency;
}
