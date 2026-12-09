using System.Diagnostics;
using System.Runtime.InteropServices;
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
        var watch = Stopwatch.StartNew();

        var result = Child(TimeSpan.FromMilliseconds(500), "hang").Launch(Job());

        watch.Stop();
        Assert.Equal(LaunchOutcome.FallBack, result.Outcome);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"Took {watch.Elapsed}.");
        Assert.Null(Await(result.Completion));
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
        string name = "inheritable-" + Guid.NewGuid().ToString("N") + ".tmp";
        string path = Path.Combine(_temp, name);
        using var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Inheritable, 1, FileOptions.DeleteOnClose);
        long value = file.SafeFileHandle.DangerousGetHandle();

        var result = Child(ReadyTimeout, "probe-handle", value.ToString(System.Globalization.CultureInfo.InvariantCulture), name).Launch(Job());

        Assert.Equal(LaunchOutcome.FallBack, result.Outcome);
        Assert.Equal("absent", result.Reason);
    }

    [Fact]
    public void Failed_start_closes_both_client_pipe_handles()
    {
        var seen = new List<nint>();
        var launcher = new JobLauncher(Path.Combine(_temp, "missing-" + Guid.NewGuid().ToString("N") + ".exe"), ReadyTimeout)
        {
            ClientHandlesObserver = (a, b) => seen.AddRange([a, b]),
        };

        var result = launcher.Launch(Job());

        Assert.Equal(LaunchOutcome.FallBack, result.Outcome);
        Assert.Equal(2, seen.Count);
        foreach (nint handle in seen)
        {
            Assert.False(GetHandleInformation(handle, out _), $"Client pipe handle {handle} was left open.");
        }
    }

    [Fact]
    public void Anything_failing_after_go_is_still_committed()
    {
        var launcher = new JobLauncher(ChildPath, ReadyTimeout, ["ready"])
        {
            AfterGoWritten = () => throw new InvalidOperationException("after go"),
        };

        var result = launcher.Launch(Job());

        Assert.Equal(LaunchOutcome.Committed, result.Outcome);
        Assert.Null(Await(result.Completion));
    }

#pragma warning disable SYSLIB1054 // A test-only probe: not worth enabling unsafe code in this project.
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetHandleInformation(nint hObject, out uint lpdwFlags);
#pragma warning restore SYSLIB1054
}
