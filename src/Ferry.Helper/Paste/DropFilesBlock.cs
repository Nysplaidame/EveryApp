using System.Buffers.Binary;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Ferry.Helper.Paste;

/// <summary>
/// The check every CF_HDROP block passes before it reaches <c>DragQueryFile</c>. Any process on the desktop can put a
/// block on the clipboard, and shell32 trusts the block's own offsets: a list start outside the block, or a list with
/// no double-null end, makes it read past the allocation. Used by the clipboard snapshot and by Windows' paste.
/// </summary>
internal static unsafe class DropFilesBlock
{
    /// <summary>sizeof(DROPFILES): pFiles, pt.x, pt.y, fNC, fWide.</summary>
    internal const int HeaderSize = 20;

    /// <summary>
    /// A block that DragQueryFile can read without running past its end: a DROPFILES header, a list start inside the
    /// block (after the header), and a double-null end inside the block.
    /// </summary>
    internal static bool IsWellFormed(ReadOnlySpan<byte> block)
    {
        if (block.Length < HeaderSize) return false;
        uint start = BinaryPrimitives.ReadUInt32LittleEndian(block);
        if (start < HeaderSize || start >= (uint)block.Length) return false;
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

    /// <summary>
    /// True when the memory block is a complete file list (see <see cref="IsWellFormed"/>). Locks the block and reads
    /// its real size from <c>GlobalSize</c>, so nothing outside the allocation is looked at.
    /// </summary>
    internal static bool IsReadable(HGLOBAL block)
    {
        if (block.IsNull) return false;
        void* p = PInvoke.GlobalLock(block);
        if (p is null) return false;
        try
        {
            nuint size = PInvoke.GlobalSize(block); // read while locked: the block cannot move or change size now
            if (size < HeaderSize || size > int.MaxValue) return false;
            return IsWellFormed(new ReadOnlySpan<byte>(p, (int)size));
        }
        finally
        {
            PInvoke.GlobalUnlock(block);
        }
    }
}
