using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ferry.Helper.Paste;

/// <summary>
/// Cheap, allocation-free look at the foreground window for the keyboard hook: is it Explorer or the desktop, is the
/// Explorer process the real one, is the focused control inside the folder view, is it a text box.
/// Class names are compared from a stack buffer against constants, so nothing is allocated.
/// </summary>
internal static class ForegroundProbe
{
    private const int MaxParentSteps = 32;

    public static void Fill(ref KeyFacts facts, ExplorerProcessCache cache) => Fill(ref facts, cache, out _, out _, out _);

    public static void Fill(ref KeyFacts facts, ExplorerProcessCache cache, out nint activeTab) => Fill(ref facts, cache, out activeTab, out _, out _);

    /// <summary>
    /// Fills the window facts. <paramref name="activeTab"/> is the <c>ShellTabWindowClass</c> window holding the focus, or 0.
    /// <paramref name="foreground"/> is the foreground window these facts describe. Use it, not a second
    /// <c>GetForegroundWindow</c> call: the foreground can change between two calls, and the tab and window must match.
    /// <paramref name="processId"/> is the process that owns that window (0 when it is not Explorer or the desktop):
    /// the paste worker checks that the shell window it finds really is served by this process.
    /// </summary>
    public static unsafe void Fill(ref KeyFacts facts, ExplorerProcessCache cache, out nint activeTab, out nint foreground, out uint processId)
    {
        activeTab = 0;
        processId = 0;
        HWND fg = PInvoke.GetForegroundWindow();
        foreground = (nint)fg.Value;
        Span<char> name = stackalloc char[64];

        ForegroundKind kind = KindOf(ClassOf(fg, name));
        if (kind == ForegroundKind.Other)
        {
            facts = facts with
            {
                Foreground = ForegroundKind.Other,
                ExplorerProcessTrusted = false,
                FocusInFolderView = false,
                FocusIsEdit = false,
            };
            return;
        }

        uint pid;
        uint thread = PInvoke.GetWindowThreadProcessId(fg, &pid);
        bool trusted = cache.IsTrusted(pid, (nint)fg.Value);
        processId = pid;

        HWND focus = default;
        var info = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
        if (thread != 0 && PInvoke.GetGUIThreadInfo(thread, ref info)) focus = info.hwndFocus;

        bool inView = false;
        bool isEdit = false;
        if (!focus.IsNull)
        {
            isEdit = ClassOf(focus, name).SequenceEqual("Edit");

            // Walk up from the focused control. It must sit inside the folder view, not the address bar,
            // search box, navigation pane or a rename box.
            HWND h = focus;
            for (int step = 0; step < MaxParentSteps && !h.IsNull && h != fg; step++)
            {
                ReadOnlySpan<char> c = ClassOf(h, name);
                if (c.SequenceEqual("SHELLDLL_DefView")) inView = true;
                else if (c.SequenceEqual("ShellTabWindowClass")) { activeTab = h; break; }
                h = PInvoke.GetParent(h);
            }
        }

        facts = facts with
        {
            Foreground = kind,
            ExplorerProcessTrusted = trusted,
            FocusInFolderView = inView,
            FocusIsEdit = isEdit,
        };
    }

    private static ForegroundKind KindOf(ReadOnlySpan<char> className)
    {
        if (className.SequenceEqual("CabinetWClass") || className.SequenceEqual("ExploreWClass")) return ForegroundKind.ExplorerWindow;
        if (className.SequenceEqual("Progman") || className.SequenceEqual("WorkerW")) return ForegroundKind.Desktop;
        return ForegroundKind.Other;
    }

    private static unsafe ReadOnlySpan<char> ClassOf(HWND window, Span<char> buffer)
    {
        if (window.IsNull) return default;
        int length;
        fixed (char* p = buffer) length = PInvoke.GetClassName(window, p, buffer.Length);
        return length > 0 ? buffer[..length] : default;
    }
}
