using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ferry.Helper.Host;

/// <summary>
/// The tray icon and its menu, on the thread that creates it (the main thread), with raw <c>Shell_NotifyIcon</c>.
/// The owner window is a hidden top-level window rather than a message-only one, because only top-level windows hear
/// the <c>TaskbarCreated</c> broadcast that says Explorer restarted and the icon must be added again.
/// <para>Menu: "Catch Ctrl+V in File Explorer" (on by default), "Start with Windows", "Exit".</para>
/// <para>The icon is Windows' stock application icon for now: the repo has no Ferry .ico yet.</para>
/// </summary>
internal sealed unsafe class TrayIcon : IDisposable
{
    private const uint CallbackMessage = PInvoke.WM_APP + 1;
    private const uint NoticeMessage = PInvoke.WM_APP + 2;
    private const uint IconId = 1;
    private const uint NotifyIconVersion4 = 4; // NOTIFYICON_VERSION_4
    private const uint CmdCatchPaste = 1;
    private const uint CmdStartWithWindows = 2;
    private const uint CmdExit = 3;

    [ThreadStatic] private static TrayIcon? t_current;

    private readonly PasteSwitches _switches;
    private readonly HelperLog _log;
    private readonly string _className = "FerryHelperTray." + Guid.NewGuid().ToString("N");
    private readonly uint _taskbarCreated;
    private readonly HMODULE _module;
    private readonly HICON _icon;
    private readonly string _tooltip = Strings.TrayTooltip;
    private readonly string _noticeTitle = Strings.AppTitle;
    private readonly string _noticeText = Strings.NoticeCouldNotPaste;
    private HWND _hwnd;
    private bool _added;
    private int _disposed;

    /// <summary>Creates the hidden window and adds the icon. Call <see cref="Run"/> on the same thread.</summary>
    public TrayIcon(PasteSwitches switches, HelperLog log)
    {
        _switches = switches;
        _log = log;
        _module = PInvoke.GetModuleHandle((PCWSTR)null);
        fixed (char* name = "TaskbarCreated") _taskbarCreated = PInvoke.RegisterWindowMessage(name);
        _icon = PInvoke.LoadIcon(default, PInvoke.IDI_APPLICATION);
        t_current = this;

        fixed (char* name = _className)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = (HINSTANCE)_module.Value,
                lpszClassName = name,
            };
            if (PInvoke.RegisterClassEx(in wc) == 0) throw new InvalidOperationException("The tray window class could not be registered.");
            _hwnd = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW, name, default, 0, 0, 0, 0, 0, default, default, (HINSTANCE)_module.Value, null);
        }
        if (_hwnd.IsNull) throw new InvalidOperationException("The tray window could not be created.");
        AddIcon();
    }

    /// <summary>Shows the "Ferry couldn't paste here" notice. Safe from any thread: it posts to the tray window.</summary>
    public void ShowCouldNotPaste()
    {
        HWND hwnd = _hwnd;
        if (!hwnd.IsNull) PInvoke.PostMessage(hwnd, NoticeMessage, default, default);
    }

    /// <summary>Runs the message loop until the user picks Exit.</summary>
    public static void Run()
    {
        while (PInvoke.GetMessage(out MSG msg, default, 0, 0) > 0)
        {
            PInvoke.TranslateMessage(in msg);
            PInvoke.DispatchMessage(in msg);
        }
    }

    /// <summary>Removes the icon and the window. Same thread as the constructor.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        RemoveIcon();
        HWND hwnd = _hwnd;
        _hwnd = default;
        if (!hwnd.IsNull) PInvoke.DestroyWindow(hwnd);
        fixed (char* name = _className) PInvoke.UnregisterClass(name, (HINSTANCE)_module.Value);
        if (t_current == this) t_current = null;
    }

    private NOTIFYICONDATAW Data(NOTIFY_ICON_DATA_FLAGS flags) => new()
    {
        cbSize = (uint)sizeof(NOTIFYICONDATAW),
        hWnd = _hwnd,
        uID = IconId,
        uFlags = flags,
    };

    private void AddIcon()
    {
        NOTIFYICONDATAW data = Data(NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE | NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_TIP | NOTIFY_ICON_DATA_FLAGS.NIF_SHOWTIP);
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = _icon;
        Copy(_tooltip, data.szTip.AsSpan());
        _added = PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, in data);
        if (!_added)
        {
            // Explorer may not be up yet (an early start with Windows): TaskbarCreated will bring us back.
            _log.Info("tray: icon not added yet, waiting for the taskbar");
            return;
        }
        data.Anonymous.uVersion = NotifyIconVersion4;
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_SETVERSION, in data);
    }

    private void RemoveIcon()
    {
        if (!_added || _hwnd.IsNull) return;
        NOTIFYICONDATAW data = Data(0);
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, in data);
        _added = false;
    }

    private void ShowNotice()
    {
        if (!_added) return;
        NOTIFYICONDATAW data = Data(NOTIFY_ICON_DATA_FLAGS.NIF_INFO);
        Copy(_noticeTitle, data.szInfoTitle.AsSpan());
        Copy(_noticeText, data.szInfo.AsSpan());
        data.dwInfoFlags = NOTIFY_ICON_INFOTIP_FLAGS.NIIF_INFO;
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, in data);
    }

    private void ShowMenu(int x, int y)
    {
        HMENU menu = PInvoke.CreatePopupMenu();
        if (menu.IsNull) return;
        try
        {
            Append(menu, CmdCatchPaste, Strings.MenuCatchPaste, _switches.CatchingOn);
            Append(menu, CmdStartWithWindows, Strings.MenuStartWithWindows, StartWithWindows.IsOn());
            PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, default(PCWSTR));
            Append(menu, CmdExit, Strings.MenuExit, isChecked: false);

            // Without this the menu does not close when the user clicks elsewhere.
            PInvoke.SetForegroundWindow(_hwnd);
            int command = PInvoke.TrackPopupMenu(menu,
                TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON | TRACK_POPUP_MENU_FLAGS.TPM_NONOTIFY,
                x, y, 0, _hwnd, null);
            PInvoke.PostMessage(_hwnd, PInvoke.WM_NULL, default, default);
            OnCommand((uint)command);
        }
        finally
        {
            PInvoke.DestroyMenu(menu);
        }
    }

    private static void Append(HMENU menu, uint id, string text, bool isChecked)
    {
        fixed (char* p = text)
        {
            PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING | (isChecked ? MENU_ITEM_FLAGS.MF_CHECKED : MENU_ITEM_FLAGS.MF_UNCHECKED), id, p);
        }
    }

    private void OnCommand(uint command)
    {
        switch (command)
        {
            case CmdCatchPaste:
                _switches.CatchingOn = !_switches.CatchingOn;
                _log.Info("tray: catch Ctrl+V " + (_switches.CatchingOn ? "on" : "off"));
                break;
            case CmdStartWithWindows:
                bool on = !StartWithWindows.IsOn();
                bool ok = StartWithWindows.Set(on);
                _log.Info("tray: start with Windows " + (on ? "on" : "off") + (ok ? "" : " (could not be changed)"));
                break;
            case CmdExit:
                _log.Info("tray: exit");
                PInvoke.PostQuitMessage(0);
                break;
        }
    }

    private static void Copy(string text, Span<char> buffer)
    {
        buffer.Clear();
        int length = Math.Min(text.Length, buffer.Length - 1);
        text.AsSpan(0, length).CopyTo(buffer);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        try
        {
            TrayIcon? self = t_current;
            if (self is not null && self.Handle(msg, wParam, lParam)) return default;
        }
        catch (Exception ex)
        {
            t_current?._log.Error("tray: message failed", ex); // never let an exception cross into native code
        }
        return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private bool Handle(uint msg, WPARAM wParam, LPARAM lParam)
    {
        if (msg == _taskbarCreated && _taskbarCreated != 0)
        {
            _added = false;
            AddIcon();
            return true;
        }

        switch (msg)
        {
            case CallbackMessage:
                // Version 4: the event is in the low word of lParam; the anchor point is in wParam.
                uint evt = (uint)(lParam.Value & 0xFFFF);
                if (evt == PInvoke.WM_CONTEXTMENU)
                {
                    int x = unchecked((short)(wParam.Value & 0xFFFF));
                    int y = unchecked((short)((wParam.Value >> 16) & 0xFFFF));
                    ShowMenu(x, y);
                }
                return true;
            case NoticeMessage:
                ShowNotice();
                return true;
            default:
                return false;
        }
    }
}
