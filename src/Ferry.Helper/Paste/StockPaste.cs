using System.Buffers.Binary;
using System.Diagnostics;
using Ferry.Handoff;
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
/// on all paths. The clipboard's data comes from another process and is untrusted.</para>
/// </summary>
internal static unsafe class StockPaste
{
    /// <summary>Reading the clipboard can reach into the process that put the data there: never wait longer than this.</summary>
    private static readonly TimeSpan ClipboardTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Turning a file list into shell items can reach dead network servers: give up after this, all told.</summary>
    private static readonly TimeSpan ParseBudget = TimeSpan.FromSeconds(10);

    private const int CopyEngineUserCancelled = unchecked((int)0x80270000); // COPYENGINE_E_USER_CANCELLED
    private const ushort CfHdrop = 15;       // CF_HDROP
    private const uint AspectContent = 1;    // DVASPECT_CONTENT
    private const uint TymedHGlobal = 1;     // TYMED_HGLOBAL
    private const int DropFilesSize = 20;    // sizeof(DROPFILES): pFiles, pt.x, pt.y, fNC, fWide
    private const int MaxPathChars = 32_768;
    private const int ClipboardOpenAttempts = 5;

    /// <summary>
    /// True when Windows ran the paste (the user may still have skipped or cancelled items in Windows' own dialogs).
    /// <paramref name="expectedSequence"/> is the clipboard sequence number of the copy the user meant: if the clipboard
    /// has changed by the time its data has been read, nothing is pasted (false).
    /// False when it could not: the clipboard is busy or holds no files, the target is gone, or the operation failed.
    /// </summary>
    public static bool Run(nint ownerWindow, PasteTargetHandle target, bool move, uint expectedSequence)
    {
        try
        {
            return RunCore(ownerWindow, target, move, expectedSequence);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// A clipboard file-list entry the paste will hand to the shell: only a full drive path (<c>X:\...</c>) or a
    /// network path (<c>\\server\share...</c>), as Explorer's own copies hold. Device and namespace forms
    /// (<c>\\?\</c>, <c>\\.\</c>, <c>\??\</c>, <c>::{...}</c>, <c>shell:</c>, GLOBALROOT), forward slashes and
    /// alternate data streams are refused.
    /// </summary>
    internal static bool IsAcceptableDropPath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length >= MaxPathChars) return false;
        if (path.Contains('/') || path.Contains("GLOBALROOT", StringComparison.OrdinalIgnoreCase)) return false;
        if (!Path.IsPathFullyQualified(path)) return false;

        if (IsDriveLetter(path[0]) && path.Length >= 3 && path[1] == ':' && path[2] == '\\')
            return path.IndexOf(':', 2) < 0; // a later ':' names a data stream

        if (path.Length < 5 || path[0] != '\\' || path[1] != '\\') return false;
        if (path.Contains(':')) return false;
        int serverEnd = path.IndexOf('\\', 2);
        if (serverEnd <= 2) return false; // no server name
        string server = path[2..serverEnd];
        if (server is "?" or ".") return false;
        int shareEnd = path.IndexOf('\\', serverEnd + 1);
        int shareLength = (shareEnd < 0 ? path.Length : shareEnd) - serverEnd - 1;
        return shareLength > 0;
    }

    /// <summary>How many file-list entries the paste will take: at least one, at most what a Ferry job can hold.</summary>
    internal static bool IsAcceptableDropCount(uint count) => count > 0 && count <= HandoffCodec.MaxSources;

    /// <summary>
    /// After a finished cut-and-paste, Explorer empties the clipboard so the old paths cannot be pasted again. Only
    /// then, and only if nothing new was copied since the paste started. Never after a copy.
    /// </summary>
    internal static bool ShouldClearClipboard(bool move, bool performed, bool aborted, uint sequenceBefore, uint sequenceNow) =>
        move && performed && !aborted && sequenceBefore != 0 && sequenceBefore == sequenceNow;

    /// <summary>
    /// A CF_HDROP block that DragQueryFile can read without running past its end: a DROPFILES header, a list start
    /// inside the block, and a double-null end inside the block.
    /// </summary>
    internal static bool IsWellFormedDropFiles(ReadOnlySpan<byte> block)
    {
        if (block.Length < DropFilesSize) return false;
        uint start = BinaryPrimitives.ReadUInt32LittleEndian(block);
        if (start < DropFilesSize || start >= (uint)block.Length) return false;
        bool wide = BinaryPrimitives.ReadUInt32LittleEndian(block[16..]) != 0;
        ReadOnlySpan<byte> list = block[(int)start..];
        if (wide)
        {
            bool previousWasNull = false;
            for (int i = 0; i + 1 < list.Length; i += 2)
            {
                bool isNull = list[i] == 0 && list[i + 1] == 0;
                if (isNull && previousWasNull) return true;
                previousWasNull = isNull;
            }
            return false;
        }
        return list.IndexOf((ReadOnlySpan<byte>)[0, 0]) >= 0;
    }

    private static bool RunCore(nint ownerWindow, PasteTargetHandle target, bool move, uint expectedSequence)
    {
        if (target is null || target.Pidl == 0) return false;

        uint sequenceBefore = PInvoke.GetClipboardSequenceNumber();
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
                if (items == null) items = ItemsFromFileList(data, expectedSequence);
                if (items == null || watchdog.Expired) return false;

                // The data is in hand: if the user copied something else since the key press, it is not theirs to paste.
                if (PInvoke.GetClipboardSequenceNumber() != expectedSequence) return false;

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

            bool aborted;
            try
            {
                operation->PerformOperations();
                aborted = AnyOperationsAborted(operation);
            }
            catch (Exception ex) when (ex.HResult == CopyEngineUserCancelled)
            {
                // The user stopped it in Windows' own dialog: Windows handled the paste, nothing more to do.
                aborted = true;
            }

            // The files have already moved, so the source is never told "Paste Succeeded" (that would invite it to
            // delete them). Like Explorer, only the clipboard is tidied up after a finished move.
            if (move && !aborted) ClearClipboardIfUnchanged(move, aborted, sequenceBefore);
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

    /// <summary>True when the user skipped or stopped anything, or when Windows cannot say (keep the clipboard).</summary>
    private static bool AnyOperationsAborted(IFileOperation* operation)
    {
        try
        {
            BOOL aborted = default;
            operation->GetAnyOperationsAborted(&aborted);
            return aborted;
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>Empties the clipboard, unless someone copied something new since the paste began. Best effort.</summary>
    private static void ClearClipboardIfUnchanged(bool move, bool aborted, uint sequenceBefore)
    {
        bool opened = false;
        for (int attempt = 1; attempt <= ClipboardOpenAttempts; attempt++)
        {
            if (PInvoke.OpenClipboard(default)) { opened = true; break; }
            if (attempt < ClipboardOpenAttempts) Thread.Sleep(50);
        }
        if (!opened) return;
        try
        {
            // Read again while holding the clipboard, so nothing can change between the check and the clear.
            if (ShouldClearClipboard(move, performed: true, aborted, sequenceBefore, PInvoke.GetClipboardSequenceNumber()))
                PInvoke.EmptyClipboard();
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
    }

    /// <summary>
    /// The clipboard's CF_HDROP file list as shell items, or null. Every entry is checked (<see cref="IsAcceptableDropPath"/>)
    /// before any is handed to the shell's parser (<c>SHParseDisplayName</c>). All or nothing: one bad entry, too many
    /// entries or too long a wait refuses the whole list.
    /// </summary>
    private static IShellItemArray* ItemsFromFileList(IDataObject* data, uint expectedSequence)
    {
        var format = new FORMATETC { cfFormat = CfHdrop, ptd = null, dwAspect = AspectContent, lindex = -1, tymed = TymedHGlobal };
        STGMEDIUM medium = default;
        bool haveMedium = false;
        nint[]? pidls = null;
        int parsed = 0;
        try
        {
            if (data->QueryGetData(&format).Failed) return null;
            data->GetData(&format, &medium);
            haveMedium = true;
            if (PInvoke.GetClipboardSequenceNumber() != expectedSequence) return null; // copied again: stop before parsing anything

            // The other process chooses what it hands back: only a memory block can be a file list.
            if ((uint)medium.tymed != TymedHGlobal) return null;
            HGLOBAL block = medium.u.hGlobal;
            if (block.IsNull || !IsReadableDropList(block)) return null;

            var drop = new HDROP(block.Value);
            uint count = PInvoke.DragQueryFile(drop, 0xFFFFFFFF, default, 0);
            if (!IsAcceptableDropCount(count)) return null;

            // Check every entry before parsing any, so a bad list never reaches the network.
            var paths = new string[count];
            char[] buffer = new char[MaxPathChars];
            fixed (char* p = buffer)
            {
                for (uint i = 0; i < count; i++)
                {
                    uint length = PInvoke.DragQueryFile(drop, i, p, (uint)buffer.Length);
                    if (length == 0 || length >= buffer.Length) return null;
                    string path = new(p, 0, (int)length);
                    if (!IsAcceptableDropPath(path)) return null;
                    paths[i] = path;
                }
            }

            pidls = new nint[count];
            long started = Stopwatch.GetTimestamp();
            foreach (string path in paths)
            {
                if (Stopwatch.GetElapsedTime(started) > ParseBudget) return null;

                ITEMIDLIST* pidl = null;
                HRESULT hr;
                fixed (char* p = path)
                {
                    hr = PInvoke.SHParseDisplayName(p, null, &pidl, 0, null);
                }
                if (hr.Failed || pidl == null)
                {
                    PInvoke.ILFree(pidl);
                    return null; // all or nothing: never paste only part of what the user copied
                }
                pidls[parsed++] = (nint)pidl;
            }
            if (Stopwatch.GetElapsedTime(started) > ParseBudget) return null;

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

    /// <summary>True when the memory block is a complete file list (see <see cref="IsWellFormedDropFiles"/>).</summary>
    private static bool IsReadableDropList(HGLOBAL block)
    {
        nuint size = PInvoke.GlobalSize(block);
        if (size < DropFilesSize || size > int.MaxValue) return false;
        void* p = PInvoke.GlobalLock(block);
        if (p is null) return false;
        try
        {
            return IsWellFormedDropFiles(new ReadOnlySpan<byte>(p, (int)size));
        }
        finally
        {
            PInvoke.GlobalUnlock(block);
        }
    }

    private static bool IsDriveLetter(char c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
}
