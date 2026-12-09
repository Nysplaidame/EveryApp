using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ferry.Helper.Paste;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ferry.Helper.Host;

/// <summary>
/// The low-level keyboard hook, on a thread of its own with a message loop. The callback runs for every key press on
/// the PC, so it must stay far under a millisecond: no allocation, no clipboard, no COM, no logging. Keys other than
/// V and Insert leave almost at once. A swallowed paste is put in the <see cref="PasteQueue"/> and the paste worker
/// is woken with one posted message. While the worker is busy with an earlier press, paste keys pass straight to
/// Explorer. Keystrokes are never re-sent.
/// <para>The watchdog (<see cref="HookWatchdog"/>) runs on this same thread from a 5-second timer, so a reinstalled
/// hook belongs to the thread whose message loop serves it.</para>
/// </summary>
internal sealed unsafe class HookThread : IDisposable
{
    private const uint VkV = 0x56;
    private const uint VkInsert = 0x2D;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;
    private const uint FlagLowerIlInjected = 0x02; // LLKHF_LOWER_IL_INJECTED
    private const uint FlagInjected = 0x10;        // LLKHF_INJECTED
    private const uint FlagUp = 0x80;              // LLKHF_UP
    private const int ReinstallLogEveryMs = 60_000;
    private const int TimingLogEveryMs = 600_000; // 10 minutes

    // The callback is static (it is a native function pointer); this is the one hook the process has.
    private static HookThread? s_current;

    private readonly ClipboardWatcher _watcher;
    private readonly PasteQueue _queue;
    private readonly PasteSwitches _switches;
    private readonly PasteCoordinator _worker;
    private readonly HelperLog _log;
    private readonly ExplorerProcessCache _explorer = new();
    private readonly PasteKeyTracker _tracker = new();
    private readonly HookTimingStats _timing = new(); // written by the callback and read by the timer, both on the hook thread
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);

    private HHOOK _hook;
    private volatile uint _threadId;
    private volatile uint _lastCallbackTick;
    private volatile bool _installed;
    private int _lastReinstallLog;
    private int _lastTimingLog = Environment.TickCount;
    private bool _everLoggedReinstall;
    private int _reinstallsSinceLog;
    private int _disposed;

    /// <summary>Starts the thread and installs the hook. Throws if the hook cannot be installed.</summary>
    public HookThread(ClipboardWatcher watcher, PasteQueue queue, PasteSwitches switches, PasteCoordinator worker, HelperLog log)
    {
        if (Interlocked.CompareExchange(ref s_current, this, null) is not null)
        {
            throw new InvalidOperationException("Only one keyboard hook per process.");
        }

        _watcher = watcher;
        _queue = queue;
        _switches = switches;
        _worker = worker;
        _log = log;
        _thread = new Thread(Run) { IsBackground = true, Name = "Ferry keyboard hook", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        if (!_ready.Wait(TimeSpan.FromSeconds(5)) || !_installed)
        {
            Dispose();
            throw new InvalidOperationException("The keyboard hook could not be installed.");
        }
    }

    /// <summary>Removes the hook and ends the thread.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        uint id = _threadId;
        if (id != 0 && _thread.IsAlive) PInvoke.PostThreadMessage(id, PInvoke.WM_QUIT, default, default);
        _thread.Join(TimeSpan.FromSeconds(3));
        RemoveHookNow(); // already done by the thread when it ended in time; harmless otherwise
        Interlocked.CompareExchange(ref s_current, null, this);
    }

    /// <summary>
    /// Last resort after an unhandled exception: take the hook off without waiting for the thread. Windows also
    /// removes it when the process ends.
    /// </summary>
    public static void EmergencyUnhook() => s_current?.RemoveHookNow();

    private void RemoveHookNow()
    {
        HHOOK hook = _hook;
        _hook = default;
        if (!hook.IsNull) PInvoke.UnhookWindowsHookEx(hook);
    }

    private void Run()
    {
        _threadId = PInvoke.GetCurrentThreadId();
        nuint timer = 0;
        try
        {
            PInvoke.PeekMessage(out _, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE); // create the message queue
            _installed = Install();
            if (_installed)
            {
                _lastCallbackTick = LastInputTick();
                timer = PInvoke.SetTimer(default, 0, HookWatchdog.CheckEveryMs, null);
            }
            _ready.Set();
            if (!_installed) return;

            while (PInvoke.GetMessage(out MSG msg, default, 0, 0) > 0)
            {
                if (msg.message == PInvoke.WM_TIMER && msg.hwnd.IsNull)
                {
                    CheckHook();
                    LogTimingIfDue();
                    continue;
                }
                PInvoke.TranslateMessage(in msg);
                PInvoke.DispatchMessage(in msg);
            }
        }
        catch (Exception ex)
        {
            _log.Error("hook thread stopped", ex);
        }
        finally
        {
            if (timer != 0) PInvoke.KillTimer(default, timer);
            RemoveHookNow();
            LogTiming(); // once more on the way out, so a short run still leaves a line
            _ready.Set();
        }
    }

    private bool Install()
    {
        HMODULE module = PInvoke.GetModuleHandle((PCWSTR)null);
        _hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, &HookProc, (HINSTANCE)module.Value, 0);
        if (_hook.IsNull)
        {
            _log.Error("keyboard hook could not be installed: error " + Marshal.GetLastPInvokeError());
            return false;
        }
        return true;
    }

    /// <summary>The watchdog check, on the timer. Never inside the hook callback.</summary>
    private void CheckHook()
    {
        uint input = LastInputTick();
        if (!HookWatchdog.NeedsReinstall(input, _lastCallbackTick)) return;

        RemoveHookNow();
        bool ok = Install();
        _lastCallbackTick = input; // the same input must not trigger again
        _reinstallsSinceLog++;

        // Mouse-only use also looks like "input with no key callback", so this can run every 5 s: log once a minute.
        int now = Environment.TickCount;
        if (!_everLoggedReinstall || unchecked(now - _lastReinstallLog) >= ReinstallLogEveryMs || !ok)
        {
            _log.Info($"watchdog: hook reinstalled ({_reinstallsSinceLog} since last note){(ok ? "" : ", reinstall failed")}");
            _everLoggedReinstall = true;
            _lastReinstallLog = now;
            _reinstallsSinceLog = 0;
        }
    }

    private void LogTimingIfDue()
    {
        int now = Environment.TickCount;
        if (unchecked(now - _lastTimingLog) < TimingLogEveryMs) return;
        _lastTimingLog = now;
        LogTiming();
    }

    /// <summary>Logs and resets the callback timing. Timer or thread exit only, never inside the hook callback.</summary>
    private void LogTiming()
    {
        string? line = _timing.TakeLine(Stopwatch.Frequency);
        if (line is not null) _log.Info(line);
    }

    private static uint LastInputTick()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)sizeof(LASTINPUTINFO) };
        return PInvoke.GetLastInputInfo(ref info) ? info.dwTime : (uint)Environment.TickCount;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT HookProc(int code, WPARAM wParam, LPARAM lParam)
    {
        long entered = Stopwatch.GetTimestamp();
        HookThread? self = s_current;
        LRESULT result;
        if (code >= 0)
        {
            try
            {
                if (self is not null && self.OnKey((KBDLLHOOKSTRUCT*)lParam.Value))
                {
                    self._timing.Record(Stopwatch.GetTimestamp() - entered);
                    return (LRESULT)1;
                }
            }
            catch (Exception)
            {
                // Never let an exception cross into Windows: pass the key on.
            }
        }
        result = PInvoke.CallNextHookEx(default, code, wParam, lParam);
        if (code >= 0) self?._timing.Record(Stopwatch.GetTimestamp() - entered);
        return result;
    }

    /// <summary>True to swallow the key. Hook thread only; allocation-free.</summary>
    private bool OnKey(KBDLLHOOKSTRUCT* key)
    {
        _lastCallbackTick = key->time;
        uint vk = key->vkCode;
        if (vk != VkV && vk != VkInsert) return false;

        long started = Stopwatch.GetTimestamp();
        uint flags = (uint)key->flags;
        bool isUp = (flags & FlagUp) != 0;
        int now = Environment.TickCount;
        bool bypass = _switches.BypassActive(now);
        ClipboardSnapshot? snapshot = _watcher.Current;

        var facts = new KeyFacts(
            VirtualKey: vk,
            Ctrl: Down(VkControl),
            Shift: Down(VkShift),
            Alt: Down(VkMenu), // AltGr arrives as Ctrl+RAlt, so it reads as Alt and passes
            Win: Down(VkLWin) || Down(VkRWin),
            Injected: (flags & (FlagInjected | FlagLowerIlInjected)) != 0,
            Foreground: ForegroundKind.Other,
            ExplorerProcessTrusted: false,
            FocusInFolderView: false,
            FocusIsEdit: false,
            CatchingOn: _switches.CatchingOn,
            BypassOnce: bypass,
            SnapshotSequence: snapshot?.Sequence ?? 0,
            CurrentSequence: PInvoke.GetClipboardSequenceNumber(),
            SnapshotHasFiles: snapshot?.HasFiles ?? false,
            DropEffect: snapshot?.DropEffect,
            WorkerBusy: _worker.Busy); // a paste still running: let Explorer have the key rather than queue it

        nint activeTab = 0;
        nint foreground = 0;
        uint explorerPid = 0;
        bool shouldSwallow = false;
        bool wouldSwallowWithoutBypass = false;
        if (!isUp && facts.CatchingOn && PasteRules.IsPasteChord(in facts))
        {
            ForegroundProbe.Fill(ref facts, _explorer, out activeTab, out foreground, out explorerPid);
            shouldSwallow = PasteRules.ShouldSwallow(in facts);
            wouldSwallowWithoutBypass = bypass && PasteRules.ShouldSwallow(facts with { BypassOnce = false });
        }

        KeyAction action = _tracker.OnKey(vk, isUp, shouldSwallow, key->time);

        // The bypass is spent by the next new paste press that it actually let through to Windows.
        if (wouldSwallowWithoutBypass && action == KeyAction.Pass) _switches.ClearBypass();

        switch (action)
        {
            case KeyAction.SwallowNewPaste:
                // The tracker has now recorded this key-down as swallowed, so its key-up will be swallowed too. This
                // down must therefore be swallowed whatever happens below, or the target app would get a V up with
                // no V down. Nothing here is expected to throw; the catch is so that nothing can break that pairing
                // (a lost request is only a missed paste: the user presses Ctrl+V again).
                try
                {
                    var request = new PasteRequest
                    {
                        Foreground = foreground,
                        ActiveTab = activeTab,
                        Kind = facts.Foreground,
                        ExplorerPid = explorerPid,
                        Snapshot = snapshot,
                        QueuedAt = Stopwatch.GetTimestamp(),
                    };
                    request.HookTicks = request.QueuedAt - started;
                    _queue.TryEnqueue(in request); // full: swallowed anyway, and the worker shows the notice
                    _worker.Wake();
                }
                catch (Exception)
                {
                    // Deliberately empty: see above. Not logged, to keep the hook callback free of allocation.
                }
                return true;
            case KeyAction.SwallowRepeatOrUp:
                return true;
            default:
                return false;
        }
    }

    private static bool Down(int vk) => (PInvoke.GetAsyncKeyState(vk) & 0x8000) != 0;
}
