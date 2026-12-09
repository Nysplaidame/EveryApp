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
    private const uint CfHdrop = 15; // PInvoke.CF_HDROP

    private static readonly uint PreferredDropEffectFormat = RegisterFormat();

    [ThreadStatic] private static ClipboardWatcher? t_current; // the watcher whose window procedure is running on this thread

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private uint _threadId;
    private nint _hwnd;
    private long _opens;
    private volatile ClipboardSnapshot? _snapshot;

    public ClipboardWatcher()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Ferry clipboard watcher" };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Latest snapshot, or null if none yet. A lock-free read, safe from the keyboard hook.</summary>
    public ClipboardSnapshot? Current => _snapshot;

    /// <summary>How many times this watcher called OpenClipboard (test seam).</summary>
    internal long OpenCount => Interlocked.Read(ref _opens);

    /// <summary>The clipboard's current change counter.</summary>
    public static uint SequenceNumber() => PInvoke.GetClipboardSequenceNumber();

    public void Dispose()
    {
        if (_threadId != 0) PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, default, default);
        _thread.Join(TimeSpan.FromSeconds(3));
        _ready.Dispose();
    }

    private static uint RegisterFormat()
    {
        fixed (char* name = "Preferred DropEffect") return PInvoke.RegisterClipboardFormat(name);
    }

    private void Run()
    {
        const string ClassName = "FerryHelperClipboardWatcher";
        _threadId = PInvoke.GetCurrentThreadId();
        t_current = this;
        HMODULE module = PInvoke.GetModuleHandle((PCWSTR)null);
        bool registered = false;
        HWND hwnd = default;
        fixed (char* className = ClassName)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = module,
                lpszClassName = className,
            };
            registered = PInvoke.RegisterClassEx(in wc) != 0;
            if (registered)
            {
                hwnd = PInvoke.CreateWindowEx(0, className, default, 0, 0, 0, 0, 0, HWND.HWND_MESSAGE, default, module, null);
            }

            if (!hwnd.IsNull && PInvoke.AddClipboardFormatListener(hwnd))
            {
                _hwnd = hwnd;
                TakeSnapshot(); // the clipboard may already hold files copied before the helper started
                _ready.Set();

                while (PInvoke.GetMessage(out MSG msg, default, 0, 0) > 0)
                {
                    PInvoke.TranslateMessage(in msg);
                    PInvoke.DispatchMessage(in msg);
                }
                PInvoke.RemoveClipboardFormatListener(hwnd);
            }
            else
            {
                _ready.Set();
            }

            if (!hwnd.IsNull) PInvoke.DestroyWindow(hwnd);
            if (registered) PInvoke.UnregisterClass(className, module);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        if (msg == PInvoke.WM_CLIPBOARDUPDATE)
        {
            try { t_current?.TakeSnapshot(); }
            catch (Exception) { /* never let an exception cross into native code */ }
            return default;
        }
        return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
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
            _snapshot = new ClipboardSnapshot(seq, [], null);
            return;
        }

        IReadOnlyList<string> paths = [];
        uint? effect = null;
        try
        {
            seq = PInvoke.GetClipboardSequenceNumber(); // the data read belongs to this sequence number
            HANDLE hDrop = PInvoke.GetClipboardData(CfHdrop);
            if (!hDrop.IsNull)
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
        for (int i = 0; i < count; i++)
        {
            string? path = getPath(i);
            if (string.IsNullOrEmpty(path) || path.Length > HandoffCodec.MaxPathChars || !IsWellFormed(path)) return false;
            list.Add(path);
        }
        paths = list;
        return true;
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
