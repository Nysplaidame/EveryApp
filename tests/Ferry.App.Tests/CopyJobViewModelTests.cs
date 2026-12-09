using EveryApp.Core.FileSystem;
using EveryApp.Core.Jobs;
using EveryApp.Core.Preflight;
using Ferry.App.Copy;
using Ferry.Engine;

namespace Ferry.App.Tests;

public sealed class CopyJobViewModelTests : IDisposable
{

    private readonly PauseGate _gate = new();
    private readonly CancellationTokenSource _cancel = new();
    private readonly FakeOpener _opener = new();

    public void Dispose() => _cancel.Dispose();

    private CopyJobViewModel NewVm(CopyMode mode = CopyMode.Copy, string[]? sources = null, string target = @"\\NAS\backup\Film Archive") =>
        new(mode, sources ?? [@"E:\Video\Film Archive\a.mkv", @"E:\Video\Film Archive\b.mkv"], target, _gate, _cancel, _opener);

    private static JobProgress Progress(int filesTotal = 1248, string phase = "Copying") =>
        new(141_600_000_000, 228_400_000_000, 773, filesTotal, 182_000_000, TimeSpan.FromMinutes(8), @"sub\movie_2019.mkv", phase);

    private static CopyResult Result(int copied, int skipped = 0, int failed = 0, IReadOnlyList<Problem>? problems = null, IReadOnlyList<PreflightIssue>? issues = null) =>
        new(copied, skipped, failed, problems ?? [], issues ?? [], true);

    [Fact]
    public void Cancel_tip_says_move_for_a_move_and_copy_for_a_copy()
    {
        Assert.Contains("copy", NewVm(CopyMode.Copy).CancelTip, StringComparison.Ordinal);
        Assert.Contains("move", NewVm(CopyMode.Move).CancelTip, StringComparison.Ordinal);
        Assert.DoesNotContain("copy", NewVm(CopyMode.Move).CancelTip, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Formats_progress_like_the_design()
    {
        var vm = NewVm();

        vm.Apply(Progress());

        Assert.Equal("Copying 1,248 files", vm.Title);
        Assert.Equal(@"E:\Video\Film Archive → \\NAS\backup\Film Archive", vm.FromTo);
        Assert.Equal("62%", vm.PercentText);
        Assert.Equal("About 8 min left", vm.TimeLeftText);
        Assert.Equal("141.6 GB of 228.4 GB · 182 MB/s · File 774 of 1,248", vm.SummaryLine);
        Assert.Equal("movie_2019.mkv", vm.CurrentFileName);
        Assert.Equal(JobState.Running, vm.State);
    }

    [Fact]
    public void Time_left_is_empty_until_known_and_plain_under_a_minute()
    {
        var vm = NewVm();
        Assert.Equal(string.Empty, vm.TimeLeftText);

        vm.Apply(Progress() with { Remaining = null });
        Assert.Equal(string.Empty, vm.TimeLeftText);

        vm.Apply(Progress() with { Remaining = TimeSpan.FromSeconds(40) });
        Assert.Equal("Less than a minute left", vm.TimeLeftText);
    }

    [Fact]
    public void Single_file_title_is_singular()
    {
        var vm = NewVm(sources: [@"E:\Video\movie.mkv"]);

        vm.Apply(Progress(filesTotal: 1));

        Assert.Equal("Copying 1 file", vm.Title);
        Assert.Equal(@"E:\Video → \\NAS\backup\Film Archive", vm.FromTo);
    }

    [Fact]
    public void Pause_and_resume_drive_the_gate()
    {
        var vm = NewVm();
        vm.Apply(Progress());

        vm.PauseCommand.Execute(null);
        Assert.True(_gate.IsPaused);
        Assert.Equal(JobState.Paused, vm.State);
        Assert.False(vm.PauseCommand.CanExecute(null));
        Assert.True(vm.ResumeCommand.CanExecute(null));

        vm.Apply(Progress()); // progress still arriving from files finishing their last chunk must not undo the pause
        Assert.Equal(JobState.Paused, vm.State);

        vm.ResumeCommand.Execute(null);
        Assert.False(_gate.IsPaused);
        Assert.Equal(JobState.Running, vm.State);
    }

    [Fact]
    public void Cancel_cancels_the_token_and_ends_cancelled()
    {
        var vm = NewVm();
        vm.Apply(Progress());

        vm.CancelCommand.Execute(null);

        Assert.True(_cancel.IsCancellationRequested);
        Assert.Equal(JobState.Cancelled, vm.State);
        Assert.False(vm.IsComplete);
        Assert.False(vm.CancelCommand.CanExecute(null));

        vm.Finish(Result(1248)); // a result that arrives after cancelling does not undo it
        Assert.Equal(JobState.Cancelled, vm.State);
        Assert.False(vm.AutoClose);
    }

    [Fact]
    public void Finished_without_problems_is_complete_and_auto_closes()
    {
        var vm = NewVm();
        vm.Apply(Progress());

        vm.Finish(Result(1248));

        Assert.Equal(JobState.Finished, vm.State);
        Assert.True(vm.AutoClose);
        Assert.True(vm.IsComplete);
        Assert.Equal("Copied 1,248 files", vm.FinishedText);
        Assert.Equal("100%", vm.PercentText);
    }

    [Fact]
    public void Finished_with_problems_counts_them_in_plain_words()
    {
        var vm = NewVm();
        var problems = Enumerable.Range(0, 5).Select(i => new Problem($@"E:\Video\f{i}.mkv", IoErrorKind.AccessDenied, "Could not be read")).ToArray();

        vm.Finish(Result(1240, skipped: 3, failed: 5, problems: problems));

        Assert.Equal(JobState.FinishedWithProblems, vm.State);
        Assert.False(vm.AutoClose);
        Assert.False(vm.IsComplete);
        Assert.Equal(
            "Copied 1,240 files. 3 were skipped and 5 could not be copied. The files are listed below.",
            vm.FinishedText);
        Assert.True(vm.HasProblemItems);
        Assert.Equal(5, vm.ProblemItems.Count);
        Assert.Equal(@"E:\Video\f0.mkv: Could not be read", vm.ProblemItems[0]);
    }

    [Fact]
    public void The_problem_list_stops_at_100_and_counts_the_rest()
    {
        var vm = NewVm();
        var problems = Enumerable.Range(0, 130).Select(i => new Problem($@"E:\v\f{i}.mkv", IoErrorKind.AccessDenied, "Could not be read")).ToArray();

        vm.Finish(new CopyResult(10, 0, 130, problems, [], true) { MoreProblems = 20 });

        Assert.Equal(101, vm.ProblemItems.Count);
        Assert.Equal("and 50 more", vm.ProblemItems[100]);
        Assert.Equal(@"E:\v\f99.mkv: Could not be read", vm.ProblemItems[99]);
    }

    [Fact]
    public void Without_listed_problems_the_text_does_not_point_at_a_list()
    {
        var vm = NewVm();

        vm.Finish(Result(1, skipped: 1));

        Assert.False(vm.HasProblemItems);
        Assert.Empty(vm.ProblemItems);
        Assert.DoesNotContain("below", vm.FinishedText, StringComparison.Ordinal);
        Assert.DoesNotContain("log", vm.FinishedText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_skip_alone_is_not_complete()
    {
        var vm = NewVm();

        vm.Finish(Result(1, skipped: 1));

        Assert.Equal(JobState.FinishedWithProblems, vm.State);
        Assert.Equal("Copied 1 file. 1 was skipped.", vm.FinishedText);
    }

    [Fact]
    public void Move_titles_say_moving_and_moved()
    {
        var vm = NewVm(CopyMode.Move);

        vm.Apply(Progress());
        Assert.Equal("Moving 1,248 files", vm.Title);

        vm.Finish(Result(1248));
        Assert.Equal("Moved 1,248 files", vm.FinishedText);
    }

    [Fact]
    public void A_blocked_job_fails_with_the_reason()
    {
        var vm = NewVm();
        var issue = new PreflightIssue(PreflightCode.DestinationInsideSource, @"E:\Video", CopyMessages.DestinationInsideSource);

        vm.Finish(Result(0, issues: [issue]) with { Stopped = true });

        Assert.Equal(JobState.Failed, vm.State);
        Assert.False(vm.IsComplete);
        Assert.Contains(CopyMessages.DestinationInsideSource, vm.FinishedText, StringComparison.Ordinal);
    }

    [Fact]
    public void Open_commands_open_the_source_folder_and_the_destination()
    {
        var vm = NewVm();

        vm.OpenSourceCommand.Execute(null);
        vm.OpenDestinationCommand.Execute(null);

        Assert.Equal([@"E:\Video\Film Archive", @"\\NAS\backup\Film Archive"], _opener.Opened);
    }

    private sealed class FakeOpener : IFolderOpener
    {
        public List<string> Opened { get; } = [];

        public void OpenFolder(string folder) => Opened.Add(folder);
    }
}
