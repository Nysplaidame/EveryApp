using System.Runtime.InteropServices;
using Ferry.Handoff;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ferry.Helper.Paste;

/// <summary>
/// Reads the clipboard only when it changes (<c>WM_CLIPBOARDUPDATE</c>), on its own thread with a message-only window,
/// and publishes an immutable snapshot. The paste key path never opens the clipboard: doing that at paste time races
/// Explorer's own paste. Paths are untrusted text: they are copied as strings and never opened, stat'ed or resolved.
/// Anything over the hand-off limits gives an empty snapshot, so the key passes through to Windows.
/// </summary>
internal sealed unsafe class ClipboardWatcher : IDisposable
{
    private const int OpenAttempts = 5;
    private const int OpenRetryMs = 10;
    private const nuint RetryTimerId = 1;
    private const uint RetryEveryMs = 100;
    private const int MaxRetries = 100; // about 15 s, then wait for the next clipboard change
    private const uint CfHdrop = 15; // PInvoke.CF_HDROP
    private const long MaxListBytes = HandoffCodec.MaxFrameBytes - 64 * 1024; // headroom for the rest of the job

    private static readonly uint PreferredDropEffectFormat = RegisterFormat();

    [ThreadStatic] private static ClipboardWatcher? t_current; // the watcher whose window procedure is running on this thread

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private volatile uint _threadId;
    private volatile bool _started;       // the window and the clipboard listener are up
    private volatile bool _stopRequested; // Dispose ran: do not enter (or leave) the message loop
    private int _disposed;
    private nint _hwnd;
    private long _opens;
    private int _retriesLeft; // watcher thread only
    private volatile ClipboardSnapshot? _snapshot;

    /// <summary>Starts the watcher thread. Throws if the window or the clipboard listener cannot be set up in time.</summary>
    public ClipboardWatcher()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Ferry clipboard watcher" };
        _thread.Start();
        if (!_ready.Wait(TimeSpan.FromSeconds(5)) || !_started)
        {
            Dispose(); // stop the thread and release everything before reporting the failure
            throw new InvalidOperationException("The clipboard watcher could not start.");
        }
    }

    /// <summary>Latest snapshot, or null if none yet. A lock-free read, safe from the keyboard hook.</summary>
    public ClipboardSnapshot? Current => _snapshot;

    /// <summary>How many times this watcher called OpenClipboard (test seam).</summary>
    internal long OpenCount => Interlocked.Read(ref _opens);

    /// <summary>The clipboard's current change counter.</summary>
    public static uint SequenceNumber() => PInvoke.GetClipboardSequenceNumber();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return; // once only: the thread id may be reused afterwards
        _stopRequested = true;
        uint id = _threadId;
        if (id != 0 && _thread.IsAlive) PInvoke.PostThreadMessage(id, PInvoke.WM_QUIT, default, default);
        _thread.Join(TimeSpan.FromSeconds(3));
        if (!_thread.IsAlive) _ready.Dispose(); // a thread that never stopped may still touch it: leave it alone (the event holds no OS handle until it is waited on)
    }

    private static uint RegisterFormat()
    {
        fixed (char* name = "Preferred DropEffect") return PInvoke.RegisterClipboardFormat(name);
    }

    private void Run()
    {
        // A class name of its own for every watcher: a second watcher, or one started while an old thread is still
        // winding down, must not collide with it.
        string className = "FerryHelperClipboardWatcher." + Guid.NewGuid().ToString("N");
        _threadId = PInvoke.GetCurrentThreadId();
        t_current = this;
        HMODULE module = PInvoke.GetModuleHandle((PCWSTR)null);
        bool registered = false;
        HWND hwnd = default;
        try
        {
            fixed (char* name = className)
            {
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

                if (!hwnd.IsNull && PInvoke.AddClipboardFormatListener(hwnd))
                {
                    _hwnd = hwnd;
                    _retriesLeft = MaxRetries;
                    TakeSnapshot(); // the clipboard may already hold files copied before the helper started
                    _started = true;
                    _ready.Set();

                    while (!_stopRequested && PInvoke.GetMessage(out MSG msg, default, 0, 0) > 0)
                    {
                        PInvoke.TranslateMessage(in msg);
                        PInvoke.DispatchMessage(in msg);
                    }
                    PInvoke.RemoveClipboardFormatListener(hwnd);
                }

                if (!hwnd.IsNull) PInvoke.DestroyWindow(hwnd);
                if (registered) PInvoke.UnregisterClass(name, module);
            }
        }
        finally
        {
            try { _ready.Set(); } catch (ObjectDisposedException) { /* the constructor gave up and cleaned up */ }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        if (msg == PInvoke.WM_CLIPBOARDUPDATE || (msg == PInvoke.WM_TIMER && wParam.Value == RetryTimerId))
        {
            try { t_current?.Refresh(changed: msg == PInvoke.WM_CLIPBOARDUPDATE); }
            catch (Exception) { /* never let an exception cross into native code */ }
            return default;
        }
        return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    /// <summary>Reads the clipboard after a change, or again after another program kept it busy.</summary>
    private void Refresh(bool changed)
    {
        PInvoke.KillTimer((HWND)_hwnd, RetryTimerId);
        if (changed) _retriesLeft = MaxRetries;
        TakeSnapshot();
    }

    private void TakeSnapshot()
    {
        uint seq = PInvoke.GetClipboardSequenceNumber();

        // No file list: record that without opening the clipboard at all.
        if (!PInvoke.IsClipboardFormatAvailable(CfHdrop))
        {
            _snapshot = new ClipboardSnapshot(seq, [], null);
            return;
        }

        bool opened = false;
        for (int attempt = 0; attempt < OpenAttempts && !opened; attempt++)
        {
            Interlocked.Increment(ref _opens);
            opened = PInvoke.OpenClipboard((HWND)_hwnd);
            if (!opened && attempt < OpenAttempts - 1) Thread.Sleep(OpenRetryMs);
        }
        if (!opened)
        {
            // Another program is using the clipboard. No further change message comes for this content, so look again
            // shortly; until then the key passes through to Windows.
            _snapshot = new ClipboardSnapshot(seq, [], null);
            if (_retriesLeft-- > 0) PInvoke.SetTimer((HWND)_hwnd, RetryTimerId, RetryEveryMs, null);
            return;
        }

        IReadOnlyList<string> paths = [];
        uint? effect = null;
        try
        {
            seq = PInvoke.GetClipboardSequenceNumber(); // the data read belongs to this sequence number
            HANDLE hDrop = PInvoke.GetClipboardData(CfHdrop);
            // Any process can put a CF_HDROP here. DragQueryFile trusts the block's own offsets, so check the block
            // against its real size first: a malformed one gives an empty snapshot and is never read.
            if (!hDrop.IsNull && DropFilesBlock.IsReadable(new HGLOBAL(hDrop.Value)))
            {
                var drop = new HDROP(hDrop.Value);
                // Count first: refuse before reading any path when the list is over the cap.
                uint count = PInvoke.DragQueryFile(drop, 0xFFFFFFFF, default, 0);
                if (TryBuildPaths(count, i => ReadPath(drop, (uint)i), out var built))
                {
                    paths = built;
                    effect = ReadDropEffect();
                }
            }
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
        _snapshot = new ClipboardSnapshot(seq, paths, paths.Count > 0 ? effect : null);
    }

    /// <summary>One path from the drop list, or null when it is longer than the hand-off limit (never allocated).</summary>
    private static string? ReadPath(HDROP drop, uint index)
    {
        uint length = PInvoke.DragQueryFile(drop, index, default, 0);
        if (length == 0 || length > HandoffCodec.MaxPathChars) return null;
        Span<char> buffer = stackalloc char[(int)length + 1]; // at most ~64 KB
        fixed (char* p = buffer)
        {
            uint got = PInvoke.DragQueryFile(drop, index, p, (uint)buffer.Length);
            return got == 0 ? null : new string(buffer[..(int)got]);
        }
    }

    private static uint? ReadDropEffect()
    {
        if (PreferredDropEffectFormat == 0) return null;
        HANDLE h = PInvoke.GetClipboardData(PreferredDropEffectFormat);
        if (h.IsNull) return null;
        HGLOBAL g = new(h.Value);
        if (PInvoke.GlobalSize(g) < sizeof(uint)) return null;
        void* p = PInvoke.GlobalLock(g);
        if (p is null) return null;
        try { return *(uint*)p; }
        finally { PInvoke.GlobalUnlock(g); }
    }

    /// <summary>
    /// Copies the paths out of a drop list. Refuses (empty result, false) when there are too many, any path is
    /// unreadable, empty or too long, or any path is not well-formed UTF-16 (the hand-off format refuses those too).
    /// </summary>
    internal static bool TryBuildPaths(long count, Func<int, string?> getPath, out IReadOnlyList<string> paths)
    {
        paths = [];
        if (count <= 0 || count > HandoffCodec.MaxSources) return false;

        var list = new List<string>((int)count);
        long estimate = 0;
        for (int i = 0; i < count; i++)
        {
            string? path = getPath(i);
            if (string.IsNullOrEmpty(path) || path.Length > HandoffCodec.MaxPathChars || !IsWellFormed(path)) return false;

            // Keep the whole list within one job frame (with room for the rest of the job), so it can always be handed over.
            estimate += EstimateJsonBytes(path);
            if (estimate > MaxListBytes) return false;
            list.Add(path);
        }
        paths = list;
        return true;
    }

    /// <summary>
    /// An upper bound on what one path adds to the hand-off JSON. The codec writes with relaxed escaping, which still
    /// escapes some non-ASCII characters (astral, private-use, unassigned, U+2028/U+2029) as six-byte u-escapes, so
    /// every code unit outside printable ASCII is counted at six bytes. Printable ASCII is one byte, plus one for a
    /// backslash or quote. Four more cover the two quotes, the comma and spacing.
    /// </summary>
    internal static long EstimateJsonBytes(string path)
    {
        long bytes = 4;
        foreach (char c in path)
        {
            if (c is >= (char)0x20 and <= (char)0x7E)
            {
                bytes += 1;
                if (c == (char)0x5C || c == (char)0x22) bytes += 1; // backslash, quote
            }
            else
            {
                bytes += 6; // control characters, DEL and every non-ASCII unit
            }
        }
        return bytes;
    }

    private static bool IsWellFormed(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) return false;
                i++;
            }
            else if (char.IsLowSurrogate(c))
            {
                return false;
            }
        }
        return true;
    }
}
