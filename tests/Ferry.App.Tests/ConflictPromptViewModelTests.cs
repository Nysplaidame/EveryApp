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

    private static ValueTask<ConflictRule> Ask(ConflictPromptQueue q, string name) =>
        q.ResolveAsync(
            Entry(@"E:\Video\Film Archive\" + name, 3_840_000_000, Newer),
            Entry(@"\\NAS\backup\Film Archive\" + name, 3_610_000_000, Older),
            TestContext.Current.CancellationToken);

    [Fact]
    public async Task Shows_the_current_question_in_the_design_wording()
    {
        var q = new ConflictPromptQueue(e => "movie_2019 (2).mkv", context: null);
        var vm = new ConflictPromptViewModel(q);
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
        var vm = new ConflictPromptViewModel(q);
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
}
