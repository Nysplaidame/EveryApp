using System.Buffers.Binary;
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

    private static readonly Guid IidProxyManager = new("00000008-0000-0000-C000-000000000046"); // IID_IProxyManager
    private const uint ObjRefSignature = 0x574F454D; // "MEOW"
    private const uint ObjRefStandard = 1;           // OBJREF_STANDARD
    private const int IpidOffset = 48;
    private const int ObjRefReadLimit = 4096;        // the IPID is near the start; never look further than this

    /// <summary>
    /// The folder shown in the Explorer window <paramref name="topLevel"/>. With tabs, several shell windows share one
    /// top-level window, so the one whose <c>IShellBrowser</c> window is <paramref name="activeTab"/> (the focused
    /// <c>ShellTabWindowClass</c>) wins. Without an active tab, a match only counts when exactly one shell window
    /// belongs to <paramref name="topLevel"/>; any doubt gives null.
    /// <para>Any process can register a shell window that claims the real tab's window. So the matching browser must
    /// be served by <paramref name="explorerPid"/>, the Explorer process the hook trusted; if it is not, or that cannot
    /// be told, the answer is null.</para>
    /// </summary>
    public static PasteTargetHandle? ForExplorer(nint topLevel, nint activeTab, uint explorerPid)
    {
        if (topLevel == 0 || explorerPid == 0) return null;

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
                        return IsServedBy(browser, explorerPid) ? FolderOf(browser) : null;
                    }

                    // No active tab known: only an unambiguous single match is good enough.
                    if (found is not null)
                    {
                        found.Dispose();
                        found = null;
                        return null;
                    }
                    if (!IsServedBy(browser, explorerPid)) return null;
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

    /// <summary>True only when the browser is a proxy whose server is process <paramref name="processId"/>.</summary>
    private static bool IsServedBy(IShellBrowser* browser, uint processId) =>
        TryGetServerProcessId((IUnknown*)browser, out ushort fromIpid) && ServerIdMatches(fromIpid, processId);

    /// <summary>
    /// The server process of a COM proxy, the way the well-known <c>CoGetServerPID</c> helper finds it: marshal the
    /// proxy into a memory stream and read the process id that COM writes into the interface id (IPID) of the
    /// standard object reference. False for anything that is not a standard proxy (an object in this process, a
    /// custom-marshaled one) and on any failure. The marshaled reference is always released again.
    /// </summary>
    private static bool TryGetServerProcessId(IUnknown* obj, out ushort fromIpid)
    {
        fromIpid = 0;
        IUnknown* proxyManager = null;
        IStream* stream = null;
        bool marshaled = false;
        try
        {
            // Only a proxy has a server in another process; an object living in this process is never Explorer.
            Guid iidProxyManager = IidProxyManager;
            if (obj->QueryInterface(&iidProxyManager, (void**)&proxyManager).Failed || proxyManager == null) return false;

            if (PInvoke.CreateStreamOnHGlobal(HGLOBAL.Null, true, &stream).Failed || stream == null) return false;
            Guid iidUnknown = IUnknown.IID_Guid;
            if (PInvoke.CoMarshalInterface(stream, &iidUnknown, obj, (uint)MSHCTX.MSHCTX_INPROC, null, (uint)MSHLFLAGS.MSHLFLAGS_NORMAL).Failed) return false;
            marshaled = true;

            HGLOBAL memory;
            if (PInvoke.GetHGlobalFromStream(stream, &memory).Failed || memory.IsNull) return false;
            void* p = PInvoke.GlobalLock(memory);
            if (p is null) return false;
            try
            {
                nuint size = PInvoke.GlobalSize(memory);
                int readable = (int)Math.Min(size, (nuint)ObjRefReadLimit);
                return TryReadServerProcessId(new ReadOnlySpan<byte>(p, readable), out fromIpid);
            }
            finally
            {
                PInvoke.GlobalUnlock(memory);
            }
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (marshaled)
            {
                // Hand back the reference that marshaling took, or the server keeps the object alive for nothing.
                try
                {
                    stream->Seek(0, SeekOrigin.Begin, null);
                    PInvoke.CoReleaseMarshalData(stream);
                }
                catch (Exception)
                {
                    // Nothing more to do: the stream is released below either way.
                }
            }
            if (stream != null) stream->Release();
            if (proxyManager != null) proxyManager->Release();
        }
    }

    /// <summary>
    /// Reads the server's process id from a marshaled standard object reference (OBJREF): the "MEOW" signature, the
    /// standard flag, then the IPID at byte 48 (after the signature, flags, interface id and the STDOBJREF's flags,
    /// reference count, OXID and OID). COM keeps the process id in the IPID's second field. False for any other shape.
    /// </summary>
    internal static bool TryReadServerProcessId(ReadOnlySpan<byte> objRef, out ushort fromIpid)
    {
        fromIpid = 0;
        if (objRef.Length < IpidOffset + 16) return false;
        if (BinaryPrimitives.ReadUInt32LittleEndian(objRef) != ObjRefSignature) return false;
        if (BinaryPrimitives.ReadUInt32LittleEndian(objRef[4..]) != ObjRefStandard) return false;
        fromIpid = BinaryPrimitives.ReadUInt16LittleEndian(objRef[(IpidOffset + 4)..]);
        return true;
    }

    /// <summary>
    /// The IPID has room for 16 bits of process id; COM writes 0xFFFF for any id that does not fit. So an id under
    /// 0xFFFF must match exactly, and a larger one can only be matched as 0xFFFF.
    /// </summary>
    internal static bool ServerIdMatches(ushort fromIpid, uint processId) =>
        processId != 0 && fromIpid == (processId >= 0xFFFF ? 0xFFFF : processId);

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
