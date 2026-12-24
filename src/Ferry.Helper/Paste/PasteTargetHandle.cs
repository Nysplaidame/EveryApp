using System.Buffers;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.SystemServices;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;

namespace Ferry.Helper.Paste;

/// <summary>
/// The folder a paste goes into: its shell item id list (PIDL), owned by this object, and its file-system path when it
/// has one. <see cref="FileSystemPath"/> is null for virtual folders (This PC, Home, a phone, a zip folder, a library
/// root, search results) and for anything that is not a folder. The path comes from the shell and is untrusted text: nothing here opens or resolves it.
/// <para>Create and use it on the helper's STA worker thread. <see cref="Dispose"/> frees the PIDL exactly once.</para>
/// </summary>
internal sealed unsafe class PasteTargetHandle : IDisposable
{
    private const int MaxPathChars = 32_768; // long paths: SHGetPathFromIDListEx fills any buffer it is given

    private nint _pidl;
    private bool _ownsPidl = true; // false for the test-only fake: its PIDL is a dummy the shell never sees

    private PasteTargetHandle(nint pidl, string? fileSystemPath)
    {
        _pidl = pidl;
        FileSystemPath = fileSystemPath;
    }

    ~PasteTargetHandle() => Free();

    /// <summary>The folder's file-system path, or null for a virtual folder.</summary>
    public string? FileSystemPath { get; }

    /// <summary>The folder's absolute PIDL, or 0 when the folder could not be found or the handle is disposed.</summary>
    public nint Pidl => _pidl;

    /// <summary>Takes ownership of <paramref name="pidl"/> (freed with <c>ILFree</c> on dispose). Never throws.</summary>
    internal static PasteTargetHandle FromPidl(nint pidl) => new(pidl, pidl == 0 ? null : PathOf(pidl));

    /// <summary>
    /// Tests only: a handle with a dummy non-zero PIDL and a chosen path (null for a virtual folder). No shell call is
    /// made, and the dummy is never freed. It must never reach real shell code: only fakes may receive it.
    /// </summary>
    internal static PasteTargetHandle Fake(string? fileSystemPath) => new(1, fileSystemPath) { _ownsPidl = false };

    /// <summary>A handle that points nowhere: <see cref="Pidl"/> is 0 and a stock paste into it fails.</summary>
    internal static PasteTargetHandle Nothing() => new(0, null);

    /// <summary>Parses a shell name (a folder path) with <c>SHParseDisplayName</c>. Null if the shell cannot parse it.</summary>
    internal static PasteTargetHandle? FromParsingName(string name)
    {
        try
        {
            ITEMIDLIST* pidl = null;
            HRESULT hr;
            fixed (char* p = name)
            {
                hr = PInvoke.SHParseDisplayName(p, null, &pidl, 0, null);
            }
            if (hr.Failed || pidl == null)
            {
                PInvoke.ILFree(pidl); // null is fine
                return null;
            }
            return FromPidl((nint)pidl);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Dispose()
    {
        Free();
        GC.SuppressFinalize(this);
    }

    private void Free()
    {
        nint pidl = Interlocked.Exchange(ref _pidl, 0);
        if (pidl != 0 && _ownsPidl) PInvoke.ILFree((ITEMIDLIST*)pidl);
    }

    /// <summary>
    /// True for a real file-system folder. A zip shown as a folder is a file-system folder too, but it is also a file
    /// (a stream), and only Windows can paste into it, so it gets no path.
    /// </summary>
    internal static bool IsPlainFileSystemFolder(SFGAO_FLAGS attributes) =>
        (attributes & SFGAO_FLAGS.SFGAO_FILESYSTEM) != 0
        && (attributes & SFGAO_FLAGS.SFGAO_FOLDER) != 0
        && (attributes & SFGAO_FLAGS.SFGAO_STREAM) == 0;

    /// <summary>The path only when the shell says the folder is a plain file-system folder and gives a path for it.</summary>
    private static string? PathOf(nint pidl)
    {
        IShellItem* item = null;
        char[]? buffer = null;
        try
        {
            Guid iid = IShellItem.IID_Guid;
            if (PInvoke.SHCreateItemFromIDList((ITEMIDLIST*)pidl, &iid, (void**)&item).Failed || item == null) return null;

            SFGAO_FLAGS attributes = 0;
            item->GetAttributes(SFGAO_FLAGS.SFGAO_FILESYSTEM | SFGAO_FLAGS.SFGAO_FOLDER | SFGAO_FLAGS.SFGAO_STREAM, &attributes);
            if (!IsPlainFileSystemFolder(attributes)) return null;

            buffer = ArrayPool<char>.Shared.Rent(MaxPathChars);
            fixed (char* p = buffer)
            {
                if (!PInvoke.SHGetPathFromIDListEx((ITEMIDLIST*)pidl, p, (uint)buffer.Length, GPFIDL_FLAGS.GPFIDL_DEFAULT)) return null;
                int length = new ReadOnlySpan<char>(p, buffer.Length).IndexOf('\0');
                return length > 0 ? new string(p, 0, length) : null;
            }
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (item != null) item->Release();
            if (buffer is not null) ArrayPool<char>.Shared.Return(buffer);
        }
    }
}
