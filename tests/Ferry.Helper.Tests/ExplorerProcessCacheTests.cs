using Ferry.Helper.Paste;

namespace Ferry.Helper.Tests;

public class ExplorerProcessCacheTests
{
    [Fact]
    public void Non_explorer_process_is_not_trusted()
    {
        var cache = new ExplorerProcessCache();
        Assert.False(cache.IsTrusted((uint)Environment.ProcessId));
    }

    [Fact]
    public void Process_that_cannot_be_opened_is_not_trusted()
    {
        var cache = new ExplorerProcessCache(_ => null, _ => true);
        Assert.False(cache.IsTrusted(1234));
    }

    [Fact]
    public void Reused_pid_is_rechecked()
    {
        ulong created = 100;
        int evaluations = 0;
        bool answer = true;
        var cache = new ExplorerProcessCache(_ => created, _ => { evaluations++; return answer; });

        Assert.True(cache.IsTrusted(42));
        Assert.True(cache.IsTrusted(42));
        Assert.Equal(1, evaluations); // same creation time: cached

        created = 200; // the pid now belongs to a different process
        answer = false;
        Assert.False(cache.IsTrusted(42));
        Assert.Equal(2, evaluations);
        Assert.False(cache.IsTrusted(42));
        Assert.Equal(2, evaluations);
    }

    [Fact]
    public void Probe_leaves_the_key_fields_alone()
    {
        var facts = new KeyFacts(0x56, true, false, false, false, false, ForegroundKind.Other, false, false, false, true, false, 1, 1, true, 1);
        var cache = new ExplorerProcessCache();

        ForegroundProbe.Fill(ref facts, cache, out _);

        Assert.Equal(0x56u, facts.VirtualKey);
        Assert.True(facts.Ctrl);
        Assert.True(facts.CatchingOn);
        Assert.True(facts.SnapshotHasFiles);
        if (facts.Foreground == ForegroundKind.Other)
        {
            Assert.False(facts.ExplorerProcessTrusted);
            Assert.False(facts.FocusInFolderView);
            Assert.False(facts.FocusIsEdit);
        }
    }
}
