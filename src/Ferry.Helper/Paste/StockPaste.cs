using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;

namespace Ferry.Helper.Paste;

/// <summary>
/// Windows' own paste, run by the helper when Ferry cannot take the job: the clipboard's items are copied (or moved)
/// into the target with <c>IFileOperation</c>, as Explorer does. Windows shows its own progress and conflict dialogs
/// (owned by <c>ownerWindow</c>) and records the operation so Ctrl+Z undoes it.
/// <para>Runs on the helper's STA worker thread only. Never throws; every COM object is released and every PIDL freed
/// on all paths.</para>
/// </summary>
internal static unsafe class StockPaste
{
    /// <summary>Reading the clipboard can reach into the process that put the data there: never wait longer than this.</summary>
    private static readonly TimeSpan ClipboardTimeout = TimeSpan.FromSeconds(10);

    private const int CopyEngineUserCancelled = unchecked((int)0x80270000); // COPYENGINE_E_USER_CANCELLED
    private const ushort CfHdrop = 15;       // CF_HDROP
    private const uint AspectContent = 1;    // DVASPECT_CONTENT
    private const uint TymedHGlobal = 1;     // TYMED_HGLOBAL
    private const int MaxPathChars = 32_768;

    /// <summary>
    /// True when Windows ran the paste (the user may still have skipped or cancelled items in Windows' own dialogs).
    /// False when it could not: the clipboard is busy or holds no files, the target is gone, or the operation failed.
    /// </summary>
    public static bool Run(nint ownerWindow, PasteTargetHandle target, bool move)
    {
        try
        {
            return RunCore(ownerWindow, target, move);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool RunCore(nint ownerWindow, PasteTargetHandle target, bool move)
    {
        if (target is null || target.Pidl == 0) return false;

        IDataObject* data = null;
        IShellItemArray* items = null;
        IShellItem* destination = null;
        IFileOperation* operation = null;
        try
        {
            using (var watchdog = new ComCallWatchdog(ClipboardTimeout))
            {
                // CLIPBRD_E_CANT_OPEN (someone else has the clipboard open) is a failure like any other: give up.
                if (PInvoke.OleGetClipboard(&data).Failed || data == null) return false;

                // Explorer's own copies carry shell item ids (this also covers zip folders, phones and other virtual
                // items). Other apps often put only a file list (CF_HDROP) on the clipboard: build the items from that.
                Guid iidItems = IShellItemArray.IID_Guid;
                if (PInvoke.SHCreateShellItemArrayFromDataObject(data, &iidItems, (void**)&items).Failed) items = null;
                if (items == null) items = ItemsFromFileList(data);
                if (items == null || watchdog.Expired) return false;

                uint count = 0;
                items->GetCount(&count);
                if (count == 0 || watchdog.Expired) return false;
            }

            Guid iidItem = IShellItem.IID_Guid;
            if (PInvoke.SHCreateItemFromIDList((ITEMIDLIST*)target.Pidl, &iidItem, (void**)&destination).Failed || destination == null) return false;

            if (FileOperation.CreateInstance(out operation).Failed || operation == null) return false;
            operation->SetOwnerWindow((HWND)ownerWindow);
            operation->SetOperationFlags(FILEOPERATION_FLAGS.FOF_ALLOWUNDO | FILEOPERATION_FLAGS.FOFX_ADDUNDORECORD);
            if (move) operation->MoveItems((IUnknown*)items, destination);
            else operation->CopyItems((IUnknown*)items, destination);

            try
            {
                operation->PerformOperations();
            }
            catch (Exception ex) when (ex.HResult == CopyEngineUserCancelled)
            {
                // The user stopped it in Windows' own dialog: Windows handled the paste, nothing more to do.
            }
            return true;
        }
        finally
        {
            if (operation != null) operation->Release();
            if (destination != null) destination->Release();
            if (items != null) items->Release();
            if (data != null) data->Release();
        }
    }

    /// <summary>
    /// The clipboard's CF_HDROP file list as shell items, or null. Each path is untrusted text and is only handed to
    /// the shell's own parser (<c>SHParseDisplayName</c>), as Explorer's paste would.
    /// </summary>
    private static IShellItemArray* ItemsFromFileList(IDataObject* data)
    {
        var format = new FORMATETC { cfFormat = CfHdrop, ptd = null, dwAspect = AspectContent, lindex = -1, tymed = TymedHGlobal };
        STGMEDIUM medium = default;
        bool haveMedium = false;
        nint[]? pidls = null;
        int parsed = 0;
        char[]? buffer = null;
        try
        {
            if (data->QueryGetData(&format).Failed) return null;
            data->GetData(&format, &medium);
            haveMedium = true;

            var drop = new HDROP((void*)medium.u.hGlobal.Value);
            if (drop.IsNull) return null;
            uint count = PInvoke.DragQueryFile(drop, 0xFFFFFFFF, default, 0);
            if (count == 0) return null;

            pidls = new nint[count];
            buffer = new char[MaxPathChars];
            fixed (char* p = buffer)
            {
                for (uint i = 0; i < count; i++)
                {
                    uint length = PInvoke.DragQueryFile(drop, i, p, (uint)buffer.Length);
                    if (length == 0 || length >= buffer.Length) return null;

                    ITEMIDLIST* pidl = null;
                    if (PInvoke.SHParseDisplayName(p, null, &pidl, 0, null).Failed || pidl == null)
                    {
                        PInvoke.ILFree(pidl);
                        return null; // all or nothing: never paste only part of what the user copied
                    }
                    pidls[parsed++] = (nint)pidl;
                }
            }

            IShellItemArray* items = null;
            fixed (nint* list = pidls)
            {
                if (PInvoke.SHCreateShellItemArrayFromIDLists((uint)parsed, (ITEMIDLIST**)list, &items).Failed) return null;
            }
            return items;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (pidls is not null)
            {
                for (int i = 0; i < parsed; i++) PInvoke.ILFree((ITEMIDLIST*)pidls[i]);
            }
            if (haveMedium) PInvoke.ReleaseStgMedium(&medium);
        }
    }
}
