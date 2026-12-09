using System.Diagnostics;
using Ferry.Handoff;
using Ferry.Helper.Jobs;

namespace Ferry.Helper.Tests;

public sealed class JobLauncherTests : IDisposable
{
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CompletionWait = TimeSpan.FromSeconds(15);

    private static string ChildPath => Path.Combine(AppContext.BaseDirectory, "Ferry.Handoff.TestChild.exe");

    private readonly string _temp = Directory.CreateTempSubdirectory("ferry-launcher-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private HandoffJob Job() =>
        new(HandoffCodec.CurrentVersion, Guid.NewGuid(), HandoffMode.Copy, [Path.Combine(_temp, "a.txt")], Path.Combine(_temp, "target"));

    private static JobLauncher Child(TimeSpan timeout, params string[] leading) => new(ChildPath, timeout, leading);

    private static HandoffReply? Await(Task<HandoffReply?> completion)
    {
        Assert.True(completion.Wait(CompletionWait), "Completion did not resolve in time.");
        return completion.Result;
    }

    [Fact]
    public void Test_child_is_built_next_to_the_tests() => Assert.True(File.Exists(ChildPath), ChildPath);

    [Fact]
    public void Ready_child_is_committed_and_completes()
    {
        var result = Child(ReadyTimeout, "ready").Launch(Job());

        Assert.Equal(LaunchOutcome.Committed, result.Outcome);
        var completed = Await(result.Completion);
        Assert.NotNull(completed);
        Assert.Equal(HandoffReplyKind.Completed, completed.Kind);
        Assert.True(completed.Complete);
    }

    [Fact]
    public void Refusing_child_falls_back()
    {
        var result = Child(ReadyTimeout, "refuse").Launch(Job());

        Assert.Equal(LaunchOutcome.FallBack, result.Outcome);
        Assert.Equal("test child refused", result.Reason);
        Assert.Null(Await(result.Completion));
    }

    [Fact]
    public void Hanging_child_falls_back_after_timeout()
    {
        string marker = Path.Combine(_temp, "go-marker");
        var watch = Stopwatch.StartNew();

        var result = Child(TimeSpan.FromMilliseconds(500), "hang", marker).Launch(Job());

        watch.Stop();
        Assert.Equal(LaunchOutcome.FallBack, result.Outcome);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1.5), $"Took {watch.Elapsed}.");
        Assert.Null(Await(result.Completion));
        Thread.Sleep(1000);
        Assert.False(File.Exists(marker), "The child got a go after the timeout.");
    }

    [Fact]
    public void Crashing_child_falls_back()
    {
        var result = Child(ReadyTimeout, "exit").Launch(Job());

        Assert.Equal(LaunchOutcome.FallBack, result.Outcome);
        Assert.False(string.IsNullOrEmpty(result.Reason));
    }

    [Fact]
    public void Missing_app_falls_back()
    {
        var launcher = new JobLauncher(Path.Combine(_temp, "missing-" + Guid.NewGuid().ToString("N") + ".exe"), ReadyTimeout);

        var result = launcher.Launch(Job());

        Assert.Equal(LaunchOutcome.FallBack, result.Outcome);
        Assert.False(string.IsNullOrEmpty(result.Reason));
    }

    [Fact]
    public void Relative_app_path_falls_back_without_searching()
    {
        var result = new JobLauncher("Ferry.Handoff.TestChild.exe", ReadyTimeout).Launch(Job());

        Assert.Equal(LaunchOutcome.FallBack, result.Outcome);
    }

    [Fact]
    public void Child_exiting_after_ready_never_gets_a_paste_after_go()
    {
        var result = Child(ReadyTimeout, "ready-then-exit-before-go").Launch(Job());

        // A race by design: the go either reached the pipe before the child left (committed, no completion)
        // or found it broken (fall back: the window never got a go, so it cannot copy).
        if (result.Outcome == LaunchOutcome.FallBack)
        {
            Assert.Equal("window closed before go", result.Reason);
        }

        Assert.Null(Await(result.Completion));
    }

    [Fact]
    public void Child_keeps_running_after_helper_closes_pipes_once_committed()
    {
        string marker = Path.Combine(_temp, "done-marker");

        var result = Child(ReadyTimeout, "ready-then-ignore-helper", marker).Launch(Job());

        Assert.Equal(LaunchOutcome.Committed, result.Outcome);
        Assert.Null(Await(result.Completion));
        Assert.True(File.Exists(marker), "The child did not outlive the helper's pipes.");
    }

    [Fact]
    public void Child_inherits_only_the_two_pipe_handles()
    {
        string path = Path.Combine(_temp, "inheritable.tmp");
        using var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Inheritable, 1, FileOptions.DeleteOnClose);
        long value = file.SafeFileHandle.DangerousGetHandle();

        var result = Child(ReadyTimeout, "probe-handle", value.ToString(System.Globalization.CultureInfo.InvariantCulture)).Launch(Job());

        Assert.Equal(LaunchOutcome.FallBack, result.Outcome);
        Assert.Equal("absent", result.Reason);
    }
}
