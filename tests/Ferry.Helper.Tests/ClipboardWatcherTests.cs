using Ferry.Handoff;
using Ferry.Helper.Paste;

namespace Ferry.Helper.Tests;

public class ClipboardWatcherTests
{
    private static ClipboardSnapshot? WaitFor(ClipboardWatcher watcher, Func<ClipboardSnapshot, bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var s = watcher.Current;
            if (s is not null && s.Sequence == ClipboardWatcher.SequenceNumber() && done(s)) return s;
            Thread.Sleep(50);
        }
        return watcher.Current;
    }

    [Fact, Trait("Category", "Machine")]
    public void Snapshot_follows_a_file_copy()
    {
        string a = Path.Combine(Path.GetTempPath(), "ferry-clip-a-" + Guid.NewGuid().ToString("N") + ".txt");
        string b = Path.Combine(Path.GetTempPath(), "ferry-clip-b-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(a, "a");
        File.WriteAllText(b, "b");
        try
        {
            using var sandbox = new ClipboardSandbox();
            using var watcher = new ClipboardWatcher();
            sandbox.SetFiles([a, b], effect: 1);

            var snap = WaitFor(watcher, s => s.Paths.Count == 2 && s.DropEffect == 1);

            Assert.NotNull(snap);
            Assert.True(snap.HasFiles);
            Assert.Equal([a, b], snap.Paths);
            Assert.Equal(1u, snap.DropEffect);
            Assert.Equal(ClipboardWatcher.SequenceNumber(), snap.Sequence);
        }
        finally
        {
            File.Delete(a);
            File.Delete(b);
        }
    }

    [Fact, Trait("Category", "Machine")]
    public void Text_clipboard_gives_empty_snapshot_without_opening()
    {
        using var sandbox = new ClipboardSandbox();
        using var watcher = new ClipboardWatcher();
        long opensBefore = watcher.OpenCount;

        sandbox.SetText("just some words " + Guid.NewGuid().ToString("N"));
        var snap = WaitFor(watcher, s => !s.HasFiles);

        Assert.NotNull(snap);
        Assert.False(snap.HasFiles);
        Assert.Equal(ClipboardWatcher.SequenceNumber(), snap.Sequence);
        Assert.Equal(opensBefore, watcher.OpenCount);
    }

    [Fact]
    public void Oversized_drop_list_gives_empty_snapshot()
    {
        // Too many files: refused before any path is read.
        int asked = 0;
        Assert.False(ClipboardWatcher.TryBuildPaths(HandoffCodec.MaxSources + 1, _ => { asked++; return "x"; }, out var tooMany));
        Assert.Empty(tooMany);
        Assert.Equal(0, asked);

        // One path too long.
        Assert.False(ClipboardWatcher.TryBuildPaths(2, i => i == 0 ? "ok" : new string('a', HandoffCodec.MaxPathChars + 1), out var tooLong));
        Assert.Empty(tooLong);

        // A path the reader refused to hand over.
        Assert.False(ClipboardWatcher.TryBuildPaths(1, _ => null, out var unreadable));
        Assert.Empty(unreadable);

        // A lone surrogate is not well-formed UTF-16.
        Assert.False(ClipboardWatcher.TryBuildPaths(1, _ => "bad\uD800name", out var loneHigh));
        Assert.Empty(loneHigh);
        Assert.False(ClipboardWatcher.TryBuildPaths(1, _ => "bad\uDC00name", out var loneLow));
        Assert.Empty(loneLow);

        // At the limits, and a valid surrogate pair, are fine.
        Assert.True(ClipboardWatcher.TryBuildPaths(2, i => i == 0 ? new string('a', HandoffCodec.MaxPathChars) : "pair😀", out var ok));
        Assert.Equal(2, ok.Count);
    }
}
