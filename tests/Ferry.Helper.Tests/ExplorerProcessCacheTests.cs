using Ferry.Helper.Paste;

namespace Ferry.Helper.Tests;

public class ExplorerProcessCacheTests
{
    [Fact]
    public void Non_explorer_process_is_not_trusted()
    {
        var cache = new ExplorerProcessCache();
        Assert.False(cache.IsTrusted((uint)Environment.ProcessId, 0x1234));
    }

    [Fact]
    public void Running_process_reads_as_running_and_an_ended_one_does_not()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        Assert.True(ExplorerProcessCache.IsRunning(self.Handle));

        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c exit 0")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        };
        using var child = System.Diagnostics.Process.Start(start)!;
        nint handle = child.Handle; // opened while it runs (or just after): full access, including SYNCHRONIZE
        child.WaitForExit();
        Assert.False(ExplorerProcessCache.IsRunning(handle));
    }

    [Fact]
    public void Process_id_zero_is_not_trusted_and_not_checked()
    {
        int evaluations = 0;
        var cache = new ExplorerProcessCache(_ => { evaluations++; return true; });
        Assert.False(cache.IsTrusted(0, 0x10));
        Assert.Equal(0, evaluations);
    }

    [Fact]
    public void Repeated_call_for_same_process_and_window_does_not_look_again()
    {
        int evaluations = 0;
        var cache = new ExplorerProcessCache(_ => { evaluations++; return true; });

        for (int i = 0; i < 100; i++) Assert.True(cache.IsTrusted(42, 0x100));

        Assert.Equal(1, evaluations);
    }

    [Fact]
    public void Changed_window_or_process_is_looked_at_again()
    {
        int evaluations = 0;
        bool answer = true;
        var cache = new ExplorerProcessCache(_ => { evaluations++; return answer; });

        Assert.True(cache.IsTrusted(42, 0x100));
        answer = false;
        Assert.False(cache.IsTrusted(42, 0x200)); // another window of the same id
        Assert.Equal(2, evaluations);
        Assert.False(cache.IsTrusted(42, 0x200));
        Assert.Equal(2, evaluations);

        answer = true;
        Assert.True(cache.IsTrusted(43, 0x200)); // same window value, different process id
        Assert.Equal(3, evaluations);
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
