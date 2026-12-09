using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Ferry.Helper.Paste;

namespace Ferry.Helper.Tests;

[Collection(SharedClipboard.Name)]
public class TargetLookupTests
{
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    /// <summary>The shell code only runs on an STA thread, as it will on the helper's worker thread.</summary>
    private static T OnSta<T>(Func<T> work)
    {
        T result = default!;
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "The STA thread did not finish in time.");
        error?.Throw();
        return result;
    }

    private static PasteTargetHandle FolderTarget(string path)
    {
        var target = PasteTargetHandle.FromParsingName(path);
        Assert.NotNull(target);
        return target;
    }

    [Fact, Trait("Category", "Machine")]
    public void Desktop_target_is_a_file_system_folder()
    {
        string? path = OnSta(() =>
        {
            using var target = TargetLookup.ForDesktop();
            Assert.NotEqual(0, target.Pidl);
            return target.FileSystemPath;
        });

        Assert.NotNull(path);
        Assert.Equal(
            Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Desktop)),
            Path.GetFullPath(path),
            ignoreCase: true);
    }

    [Fact, Trait("Category", "Machine")]
    public void Plain_folder_target_has_its_path()
    {
        string root = Path.Combine(Path.GetTempPath(), "ferry-target-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string? path = OnSta(() =>
            {
                using var target = FolderTarget(root);
                return target.FileSystemPath;
            });

            Assert.Equal(root, path, ignoreCase: true);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact, Trait("Category", "Machine")]
    public void Zip_folder_target_has_no_path()
    {
        string root = Path.Combine(Path.GetTempPath(), "ferry-target-" + Guid.NewGuid().ToString("N"));
        string content = Path.Combine(root, "content");
        string zip = Path.Combine(root, "a.zip");
        Directory.CreateDirectory(content);
        File.WriteAllText(Path.Combine(content, "inside.txt"), "inside");
        System.IO.Compression.ZipFile.CreateFromDirectory(content, zip);
        try
        {
            (nint pidl, string? path) = OnSta(() =>
            {
                using var target = FolderTarget(zip);
                return (target.Pidl, target.FileSystemPath);
            });

            Assert.NotEqual(0, pidl);
            Assert.Null(path); // Ferry cannot copy into a zip: the helper must use Windows' paste
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact, Trait("Category", "Machine")]
    public void Stock_paste_copies_clipboard_files()
    {
        string root = Path.Combine(Path.GetTempPath(), "ferry-stockpaste-" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "source");
        string destination = Path.Combine(root, "destination");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(destination);
        string a = Path.Combine(source, "a.txt");
        string b = Path.Combine(source, "b.txt");
        File.WriteAllText(a, "a");
        File.WriteAllText(b, "b");
        try
        {
            using var sandbox = new ClipboardSandbox();
            sandbox.SetFiles([a, b], effect: 1); // DROPEFFECT_COPY

            bool ok = OnSta(() =>
            {
                using var target = FolderTarget(destination);
                Assert.NotNull(target.FileSystemPath);
                Assert.Equal(destination, target.FileSystemPath, ignoreCase: true);
                return StockPaste.Run(0, target, move: false, expectedSequence: GetClipboardSequenceNumber());
            });

            Assert.True(ok);
            Assert.Equal("a", File.ReadAllText(Path.Combine(destination, "a.txt")));
            Assert.Equal("b", File.ReadAllText(Path.Combine(destination, "b.txt")));
            Assert.True(File.Exists(a)); // a copy, not a move
            Assert.True(File.Exists(b));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact, Trait("Category", "Machine")]
    public void Stock_paste_does_nothing_when_the_clipboard_changed_since_the_key_press()
    {
        string root = Path.Combine(Path.GetTempPath(), "ferry-stockpaste-" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "source");
        string destination = Path.Combine(root, "destination");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(destination);
        string a = Path.Combine(source, "a.txt");
        File.WriteAllText(a, "a");
        try
        {
            using var sandbox = new ClipboardSandbox();
            sandbox.SetFiles([a], effect: 1); // DROPEFFECT_COPY
            uint wrong = unchecked(GetClipboardSequenceNumber() + 1); // as if the user copied again after the key press

            bool ok = OnSta(() =>
            {
                using var target = FolderTarget(destination);
                return StockPaste.Run(0, target, move: false, expectedSequence: wrong);
            });

            Assert.False(ok);
            Assert.Empty(Directory.EnumerateFileSystemEntries(destination));
            Assert.True(File.Exists(a));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact, Trait("Category", "Machine")]
    public void Stock_paste_returns_false_without_files()
    {
        string root = Path.Combine(Path.GetTempPath(), "ferry-stockpaste-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var sandbox = new ClipboardSandbox();
            sandbox.SetText("just some words " + Guid.NewGuid().ToString("N"));

            bool ok = OnSta(() =>
            {
                using var target = FolderTarget(root);
                return StockPaste.Run(0, target, move: false, expectedSequence: GetClipboardSequenceNumber());
            });

            Assert.False(ok);
            Assert.Empty(Directory.EnumerateFileSystemEntries(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
