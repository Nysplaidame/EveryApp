using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;
using Windows.Win32.UI.WindowsAndMessaging;
using IServiceProvider = Windows.Win32.System.Com.IServiceProvider;

namespace Ferry.Helper.Paste;

/// <summary>
/// Finds the folder a paste in Explorer or on the desktop would go into. Runs on the helper's STA worker thread only,
/// never in the keyboard hook. Every COM object is released and every PIDL freed on all paths; any failure gives
/// "not found" rather than an exception.
/// </summary>
internal static unsafe class TargetLookup
{
    /// <summary>Explorer is another process: never wait on it longer than this.</summary>
    private static readonly TimeSpan ExplorerTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The folder shown in the Explorer window <paramref name="topLevel"/>. With tabs, several shell windows share one
    /// top-level window, so the one whose <c>IShellBrowser</c> window is <paramref name="activeTab"/> (the focused
    /// <c>ShellTabWindowClass</c>) wins. Without an active tab, a match only counts when exactly one shell window
    /// belongs to <paramref name="topLevel"/>; any doubt gives null.
    /// </summary>
    public static PasteTargetHandle? ForExplorer(nint topLevel, nint activeTab)
    {
        if (topLevel == 0) return null;

        IShellWindows* windows = null;
        PasteTargetHandle? found = null;
        try
        {
            using var watchdog = new ComCallWatchdog(ExplorerTimeout);
            if (ShellWindows.CreateInstance(out windows).Failed || windows == null) return null;

            int count = windows->Count;
            for (int i = 0; i < count && !watchdog.Expired; i++)
            {
                IShellBrowser* browser = BrowserAt(windows, i);
                if (browser == null) continue;
                try
                {
                    HWND tab;
                    browser->GetWindow(&tab);
                    if (PInvoke.GetAncestor(tab, GET_ANCESTOR_FLAGS.GA_ROOT) != (HWND)topLevel) continue;

                    if (activeTab != 0)
                    {
                        if (tab != (HWND)activeTab) continue;
                        return FolderOf(browser);
                    }

                    // No active tab known: only an unambiguous single match is good enough.
                    if (found is not null)
                    {
                        found.Dispose();
                        found = null;
                        return null;
                    }
                    found = FolderOf(browser);
                    if (found is null) return null;
                }
                catch (Exception)
                {
                    // A tab closing while we look is normal: skip it.
                }
                finally
                {
                    browser->Release();
                }
            }

            if (watchdog.Expired)
            {
                found?.Dispose();
                return null;
            }
            PasteTargetHandle? result = found;
            found = null;
            return result;
        }
        catch (Exception)
        {
            found?.Dispose();
            return null;
        }
        finally
        {
            if (windows != null) windows->Release();
        }
    }

    /// <summary>
    /// The desktop folder. If the shell cannot give it, the handle points nowhere (<see cref="PasteTargetHandle.Pidl"/>
    /// is 0), so a stock paste into it fails instead of guessing.
    /// </summary>
    public static PasteTargetHandle ForDesktop()
    {
        try
        {
            ITEMIDLIST* pidl = null;
            Guid desktop = PInvoke.FOLDERID_Desktop;
            if (PInvoke.SHGetKnownFolderIDList(&desktop, 0, HANDLE.Null, &pidl).Failed || pidl == null)
            {
                PInvoke.ILFree(pidl);
                return PasteTargetHandle.Nothing();
            }
            return PasteTargetHandle.FromPidl((nint)pidl);
        }
        catch (Exception)
        {
            return PasteTargetHandle.Nothing();
        }
    }

    /// <summary>Shell window <paramref name="index"/> -> its top-level browser, or null. The caller releases it.</summary>
    private static IShellBrowser* BrowserAt(IShellWindows* windows, int index)
    {
        IDispatch* item = null;
        IServiceProvider* services = null;
        try
        {
            VARIANT v = default;
            v.vt = VARENUM.VT_I4;
            v.lVal = index;
            item = windows->Item(v);
            if (item == null) return null;

            Guid iidServices = IServiceProvider.IID_Guid;
            if (item->QueryInterface(&iidServices, (void**)&services).Failed || services == null) return null;

            Guid service = PInvoke.SID_STopLevelBrowser;
            Guid iidBrowser = IShellBrowser.IID_Guid;
            IShellBrowser* browser = null;
            services->QueryService(&service, &iidBrowser, (void**)&browser);
            return browser;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (services != null) services->Release();
            if (item != null) item->Release();
        }
    }

    /// <summary>The folder the browser's active view shows: view -> <c>IFolderView</c> -> <c>IPersistFolder2</c> -> PIDL.</summary>
    private static PasteTargetHandle? FolderOf(IShellBrowser* browser)
    {
        IShellView* view = null;
        IFolderView* folderView = null;
        IPersistFolder2* folder = null;
        try
        {
            browser->QueryActiveShellView(&view);
            if (view == null) return null;

            Guid iidFolderView = IFolderView.IID_Guid;
            if (view->QueryInterface(&iidFolderView, (void**)&folderView).Failed || folderView == null) return null;

            Guid iidFolder = IPersistFolder2.IID_Guid;
            folderView->GetFolder(&iidFolder, (void**)&folder);
            if (folder == null) return null;

            ITEMIDLIST* pidl = null;
            folder->GetCurFolder(&pidl);
            return pidl == null ? null : PasteTargetHandle.FromPidl((nint)pidl);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (folder != null) folder->Release();
            if (folderView != null) folderView->Release();
            if (view != null) view->Release();
        }
    }
}
