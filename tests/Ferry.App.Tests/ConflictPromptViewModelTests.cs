using EveryApp.Core.FileSystem;
using Ferry.App.Conflicts;
using Ferry.Engine;

namespace Ferry.App.Tests;

public class ConflictPromptViewModelTests
{
    private static readonly DateTime Older = new(2023, 2, 2, 18, 5, 0, DateTimeKind.Utc);
    private static readonly DateTime Newer = new(2024, 3, 12, 21, 40, 0, DateTimeKind.Utc);

    private static FileEntry Entry(string path, long length, DateTime when) =>
        new(path, length, FileAttributes.Normal, when, when, false, 0, 0);

    /// <summary>A clock that moves on every read, so a click is never "too soon".</summary>
    private static Func<long> Clock()
    {
        long t = 0;
        return () => t += 1000;
    }

    private static ValueTask<ConflictRule> Ask(ConflictPromptQueue q, string name) =>
        q.ResolveAsync(
            Entry(@"E:\Video\Film Archive\" + name, 3_840_000_000, Newer),
            Entry(@"\\NAS\backup\Film Archive\" + name, 3_610_000_000, Older),
            TestContext.Current.CancellationToken);

    [Fact]
    public async Task During_a_move_the_hint_says_moving()
    {
        var q = new ConflictPromptQueue(e => "movie_2019 (2).mkv", context: null);
        var vm = new ConflictPromptViewModel(q, Clock(), isMove: true);

        var a = Ask(q, "movie_2019.mkv").AsTask();

        Assert.EndsWith(" Other files keep moving while you decide.", vm.Comparison, StringComparison.Ordinal);
        vm.SkipCommand.Execute(null);
        await a;
    }

    [Fact]
    public async Task Shows_the_current_question_in_the_design_wording()
    {
        var q = new ConflictPromptQueue(e => "movie_2019 (2).mkv", context: null);
        var vm = new ConflictPromptViewModel(q, Clock());
        Assert.False(vm.HasPrompt);

        var a = Ask(q, "movie_2019.mkv").AsTask();

        Assert.True(vm.HasPrompt);
        Assert.Equal("movie_2019.mkv", vm.FileName);
        Assert.Equal(@" already exists in \\NAS\backup\Film Archive. Which one do you want to keep?", vm.QuestionRest);
        Assert.Equal(@"From E:\Video\Film Archive", vm.IncomingFolder);
        Assert.Equal(@"In \\NAS\backup\Film Archive", vm.ExistingFolder);
        Assert.Equal("3.84 GB", vm.IncomingSize);
        Assert.True(vm.IncomingIsNewer);
        Assert.False(vm.ExistingIsNewer);
        Assert.EndsWith(" Other files keep copying while you decide.", vm.Comparison, StringComparison.Ordinal);
        Assert.Equal("Keep both saves the new one as movie_2019 (2).mkv", vm.KeepBothHint);
        Assert.False(vm.HasMore);

        vm.SkipCommand.Execute(null);
        Assert.Equal(ConflictRule.Skip, await a);
        Assert.False(vm.HasPrompt);
    }

    [Fact]
    public async Task Counts_the_waiting_questions_and_applies_to_all()
    {
        var q = new ConflictPromptQueue(e => "x (2)", context: null);
        var vm = new ConflictPromptViewModel(q, Clock());
        var tasks = new[] { Ask(q, "a").AsTask(), Ask(q, "b").AsTask(), Ask(q, "c").AsTask() };

        Assert.True(vm.HasMore);
        Assert.Equal("(2 more)", vm.MoreText);

        vm.ApplyToAll = true;
        vm.ReplaceCommand.Execute(null);

        foreach (var t in tasks)
        {
            Assert.Equal(ConflictRule.Overwrite, await t);
        }

        Assert.False(vm.HasPrompt);
        Assert.False(vm.ApplyToAll);
    }

    [Fact]
    public async Task Ignores_clicks_just_after_a_new_question_appears()
    {
        long now = 0;
        var q = new ConflictPromptQueue(e => "x (2)", context: null);
        var vm = new ConflictPromptViewModel(q, () => now);
        var a = Ask(q, "a").AsTask();

        vm.SkipCommand.Execute(null); // too soon: not read yet
        Assert.False(a.IsCompleted);

        now = 400;
        vm.SkipCommand.Execute(null);
        Assert.Equal(ConflictRule.Skip, await a);
    }

    [Fact]
    public async Task A_fast_double_click_answers_only_the_question_that_was_shown()
    {
        long now = 0;
        var context = new QueuedContext();
        var q = new ConflictPromptQueue(e => "x (2)", context);
        var vm = new ConflictPromptViewModel(q, () => now);
        var a = Ask(q, "a").AsTask();
        var b = Ask(q, "b").AsTask();
        context.Run(); // the window sees question a
        now = 1000;

        vm.ReplaceCommand.Execute(null); // first click: answers a; the queue now holds b, but the window has not been told yet
        vm.ReplaceCommand.Execute(null); // second click, before the window has seen b

        Assert.Equal(ConflictRule.Overwrite, await a);
        Assert.False(b.IsCompleted);
        Assert.Equal("b", Path.GetFileName(q.Current!.Incoming.FullPath));

        context.Run(); // the window now shows b, and b waits for its own click
        Assert.Equal("b", vm.FileName);
        now = 1100;
        vm.ReplaceCommand.Execute(null); // under 300 ms after b appeared
        Assert.False(b.IsCompleted);
    }

    private sealed class QueuedContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _posts = new();

        public override void Post(SendOrPostCallback d, object? state) => _posts.Enqueue((d, state));

        public void Run()
        {
            while (_posts.TryDequeue(out var post))
            {
                post.Callback(post.State);
            }
        }
    }
}
