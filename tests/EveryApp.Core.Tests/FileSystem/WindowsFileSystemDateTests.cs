using System.ComponentModel;
using System.Runtime.InteropServices;
using EveryApp.Core.FileSystem;
using Microsoft.Win32.SafeHandles;

namespace EveryApp.Core.Tests.FileSystem;

/// <summary>Dates on real files and folders: ones Windows stores but .NET cannot hold, and dates set on folders.</summary>
public sealed class WindowsFileSystemDateTests : IDisposable
{
    private static readonly DateTime Created = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly DateTime Written = new(2021, 6, 7, 8, 9, 10, DateTimeKind.Utc);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "everyapp-dates-" + Guid.NewGuid().ToString("N"));
    private readonly WindowsFileSystem _fs = new();

    public WindowsFileSystemDateTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [Fact]
    public void FileDateBeyondTheYear9999_ReadsAsTheLatestDate()
    {
        var file = FileWithRawDate(0x7000000000000000);

        Assert.Equal(DateTime.MaxValue, _fs.GetEntry(file).LastWriteTimeUtc);
        Assert.Equal(DateTime.MaxValue, Assert.Single(_fs.EnumerateChildren(_root)).LastWriteTimeUtc);
        Assert.Equal(DateTimeKind.Utc, _fs.GetEntry(file).LastWriteTimeUtc.Kind);
    }

    [Fact]
    public void LatestDate_CanBeSetOnACopy()
    {
        var file = Path.Combine(_root, "copy.txt");
        File.WriteAllText(file, "x");

        _fs.SetMetadata(file, FileAttributes.Normal, Created, DateTime.MaxValue);

        Assert.Equal(DateTime.MaxValue, _fs.GetEntry(file).LastWriteTimeUtc);
    }

    [Fact]
    public void SetMetadata_OnAFolder_SetsDatesAndAttributes()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "folder")).FullName;

        _fs.SetMetadata(folder, FileAttributes.Directory | FileAttributes.Hidden, Created, Written);

        var entry = _fs.GetEntry(folder);
        Assert.Equal(Created, entry.CreationTimeUtc);
        Assert.Equal(Written, entry.LastWriteTimeUtc);
        Assert.True(entry.Attributes.HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void SetMetadata_OnAFolderSwappedForALink_LeavesTheLinksTargetAlone()
    {
        var target = Directory.CreateDirectory(Path.Combine(_root, "target")).FullName;
        var before = _fs.GetEntry(target);
        var link = Path.Combine(_root, "link");
        WindowsFileSystemSafetyTests.MakeJunction(link, target);

        _fs.SetMetadata(link, FileAttributes.Directory, Created, Written);

        Assert.Equal(before.CreationTimeUtc, _fs.GetEntry(target).CreationTimeUtc);
        Assert.Equal(before.LastWriteTimeUtc, _fs.GetEntry(target).LastWriteTimeUtc);
        Directory.Delete(link);
    }

    private string FileWithRawDate(long fileTime)
    {
        var file = Path.Combine(_root, "odd.txt");
        File.WriteAllText(file, "x");
        using var handle = File.OpenHandle(file, FileMode.Open, FileAccess.ReadWrite);
        if (!NativeMethods.SetFileTime(handle, IntPtr.Zero, IntPtr.Zero, ref fileTime))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        return file;
    }

    private static class NativeMethods
    {
#pragma warning disable SYSLIB1054 // Generated imports need unsafe code, which this test project does not allow.
        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetFileTime(SafeFileHandle file, IntPtr created, IntPtr accessed, ref long written);
#pragma warning restore SYSLIB1054
    }
}
