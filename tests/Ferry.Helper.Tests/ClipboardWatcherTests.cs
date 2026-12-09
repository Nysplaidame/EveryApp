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

    [Fact, Trait("Category", "Machine")]
    public void Two_watchers_both_get_a_snapshot()
    {
        string a = Path.Combine(Path.GetTempPath(), "ferry-clip-c-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(a, "a");
        try
        {
            using var sandbox = new ClipboardSandbox();
            using var first = new ClipboardWatcher();
            using var second = new ClipboardWatcher(); // overlaps the first: its window class must not clash
            sandbox.SetFiles([a], effect: 2);

            var s1 = WaitFor(first, s => s.Paths.Count == 1);
            var s2 = WaitFor(second, s => s.Paths.Count == 1);

            Assert.Equal([a], s1?.Paths);
            Assert.Equal([a], s2?.Paths);

            first.Dispose();
            first.Dispose(); // a second Dispose does nothing
            using var third = new ClipboardWatcher(); // one after another works too
            Assert.Equal([a], WaitFor(third, s => s.Paths.Count == 1)?.Paths);
        }
        finally
        {
            File.Delete(a);
        }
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

        // Total size: a list that would not fit one job frame is refused even though every path is within its own limit.
        string longPath = new('a', 300);
        Assert.False(ClipboardWatcher.TryBuildPaths(60_000, _ => longPath, out var tooBig)); // about 18 MB of paths
        Assert.Empty(tooBig);
        string maxPath = new('a', HandoffCodec.MaxPathChars);
        Assert.False(ClipboardWatcher.TryBuildPaths(HandoffCodec.MaxSources, _ => maxPath, out var hostile));
        Assert.Empty(hostile);

        // Tens of thousands of long paths still fit.
        Assert.True(ClipboardWatcher.TryBuildPaths(50_000, _ => longPath, out var many));
        Assert.Equal(50_000, many.Count);
    }

    [Fact]
    public void Json_size_estimate_counts_bytes_escapes_and_quotes()
    {
        Assert.Equal(4 + 3, ClipboardWatcher.EstimateJsonBytes("abc"));
        Assert.Equal(4 + 2 + 1, ClipboardWatcher.EstimateJsonBytes("a\\"));          // backslash: one extra
        Assert.Equal(4 + 2 + 1, ClipboardWatcher.EstimateJsonBytes("a\""));          // quote: one extra
        Assert.Equal(4 + 1 + 6, ClipboardWatcher.EstimateJsonBytes("\u0001"));       // control char: six extra
        Assert.Equal(4 + 2, ClipboardWatcher.EstimateJsonBytes("\u00e9"));           // two UTF-8 bytes
        Assert.Equal(4 + 3, ClipboardWatcher.EstimateJsonBytes("\u20ac"));           // three UTF-8 bytes
        Assert.Equal(4 + 4, ClipboardWatcher.EstimateJsonBytes("\U0001F600"));       // surrogate pair: four bytes
    }
}
