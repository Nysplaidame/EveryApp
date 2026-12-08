using System.ComponentModel;
using EveryApp.Core.FileSystem;
using Ferry.App.Conflicts;
using Ferry.Engine;

namespace Ferry.App.Tests;

public class ConflictPromptQueueTests
{
    private static readonly DateTime When = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private static FileEntry Entry(string name, long length = 1) =>
        new(name, length, FileAttributes.Normal, When, When, false, 0, 0);

    private static ConflictPromptQueue NewQueue(SynchronizationContext? context = null) =>
        new(e => "x (2).txt", context);

    private static ValueTask<ConflictRule> Ask(ConflictPromptQueue q, string name) =>
        AskWith(q, name, TestContext.Current.CancellationToken);

    private static ValueTask<ConflictRule> AskWith(ConflictPromptQueue q, string name, CancellationToken ct) =>
        q.ResolveAsync(Entry(name), Entry("existing-" + name), ct);

    [Fact]
    public async Task Concurrent_conflicts_are_shown_one_at_a_time()
    {
        var q = NewQueue();
        var a = Ask(q, "a").AsTask();
        var b = Ask(q, "b").AsTask();
        var c = Ask(q, "c").AsTask();

        Assert.Equal("a", q.Current!.Incoming.FullPath);
        Assert.Equal(2, q.WaitingCount);
        Assert.Equal("x (2).txt", q.Current.KeepBothName);
        Assert.False(b.IsCompleted);

        q.Answer(ConflictAnswer.Replace, applyToAll: false);
        Assert.Equal(ConflictRule.Overwrite, await a);
        Assert.Equal("b", q.Current!.Incoming.FullPath);
        Assert.Equal(1, q.WaitingCount);

        q.Answer(ConflictAnswer.KeepBoth, applyToAll: false);
        Assert.Equal(ConflictRule.KeepBoth, await b);
        Assert.Equal("c", q.Current!.Incoming.FullPath);
        Assert.Equal(0, q.WaitingCount);

        q.Answer(ConflictAnswer.Skip, applyToAll: false);
        Assert.Equal(ConflictRule.Skip, await c);
        Assert.Null(q.Current);
    }

    [Fact]
    public async Task Apply_to_all_answers_waiting_and_later_conflicts()
    {
        var q = NewQueue();
        var tasks = new[] { Ask(q, "a").AsTask(), Ask(q, "b").AsTask(), Ask(q, "c").AsTask() };

        q.Answer(ConflictAnswer.Skip, applyToAll: true);

        foreach (var t in tasks)
        {
            Assert.Equal(ConflictRule.Skip, await t);
        }

        Assert.Null(q.Current);
        Assert.Equal(0, q.WaitingCount);

        var later = Ask(q, "d");
        Assert.True(later.IsCompleted);
        Assert.Equal(ConflictRule.Skip, await later);
        Assert.Null(q.Current);
    }

    [Theory]
    [InlineData(ConflictAnswer.Replace, ConflictRule.Overwrite)]
    [InlineData(ConflictAnswer.Skip, ConflictRule.Skip)]
    [InlineData(ConflictAnswer.KeepBoth, ConflictRule.KeepBoth)]
    public async Task Answers_map_to_engine_rules(ConflictAnswer answer, ConflictRule expected)
    {
        var q = NewQueue();
        var t = Ask(q, "a").AsTask();
        q.Answer(answer, applyToAll: false);
        Assert.Equal(expected, await t);
    }

    [Fact]
    public async Task Cancelled_waiting_call_leaves_the_queue()
    {
        var q = NewQueue();
        using var cts = new CancellationTokenSource();
        var a = Ask(q, "a").AsTask();
        var b = AskWith(q, "b", cts.Token).AsTask();
        var c = Ask(q, "c").AsTask();
        Assert.Equal(2, q.WaitingCount);

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => b);
        Assert.Equal(1, q.WaitingCount);
        Assert.Equal("a", q.Current!.Incoming.FullPath);

        q.Answer(ConflictAnswer.Skip, false);
        await a;
        Assert.Equal("c", q.Current!.Incoming.FullPath);
        q.Answer(ConflictAnswer.Skip, false);
        await c;
    }

    [Fact]
    public async Task Cancelled_current_call_advances_to_the_next()
    {
        var q = NewQueue();
        using var cts = new CancellationTokenSource();
        var a = AskWith(q, "a", cts.Token).AsTask();
        var b = Ask(q, "b").AsTask();

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a);
        Assert.Equal("b", q.Current!.Incoming.FullPath);
        Assert.Equal(0, q.WaitingCount);
        q.Answer(ConflictAnswer.Skip, false);
        await b;
    }

    [Fact]
    public async Task Already_cancelled_token_throws_without_prompting()
    {
        var q = NewQueue();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AskWith(q, "a", cts.Token).AsTask());
        Assert.Null(q.Current);
    }

    [Fact]
    public void Answer_with_nothing_showing_does_nothing()
    {
        var q = NewQueue();
        q.Answer(ConflictAnswer.Skip, applyToAll: true);
        Assert.Null(q.Current);
    }

    [Fact]
    public async Task An_answer_meant_for_an_earlier_question_is_ignored()
    {
        var q = NewQueue();
        var a = Ask(q, "a").AsTask();
        var b = Ask(q, "b").AsTask();
        var shown = q.Current!;

        q.Answer(shown, ConflictAnswer.Replace, applyToAll: false);
        q.Answer(shown, ConflictAnswer.Replace, applyToAll: false); // a second click on the same, now gone, question

        Assert.Equal(ConflictRule.Overwrite, await a);
        Assert.False(b.IsCompleted);
        Assert.Equal("b", q.Current!.Incoming.FullPath);

        q.Answer(q.Current, ConflictAnswer.Skip, applyToAll: false);
        Assert.Equal(ConflictRule.Skip, await b);
    }

    [Fact]
    public async Task Property_changes_are_raised_on_the_captured_context()
    {
        var context = new RecordingContext();
        var q = NewQueue(context);
        var raised = new List<string?>();
        q.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        var a = Ask(q, "a").AsTask();
        var b = Ask(q, "b").AsTask();
        Assert.Empty(raised); // nothing raised on the calling (worker) thread
        Assert.NotEmpty(context.Posts);

        context.RunAll();
        Assert.Contains(nameof(ConflictPromptQueue.Current), raised);
        Assert.Contains(nameof(ConflictPromptQueue.WaitingCount), raised);

        q.Answer(ConflictAnswer.Skip, true);
        await a;
        await b;
    }

    [Fact]
    public async Task Many_parallel_workers_each_get_an_answer()
    {
        var q = NewQueue();
        var tasks = Enumerable.Range(0, 8).Select(i => Task.Run(() => Ask(q, "f" + i).AsTask(), TestContext.Current.CancellationToken)).ToArray();
        var seen = 0;
        while (seen < 8)
        {
            if (q.Current is not null)
            {
                q.Answer(ConflictAnswer.Replace, false);
                seen++;
            }
            else
            {
                await Task.Delay(1, TestContext.Current.CancellationToken);
            }
        }

        foreach (var t in tasks)
        {
            Assert.Equal(ConflictRule.Overwrite, await t);
        }
    }

    private sealed class RecordingContext : SynchronizationContext
    {
        public List<(SendOrPostCallback Callback, object? State)> Posts { get; } = [];

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (Posts)
            {
                Posts.Add((d, state));
            }
        }

        public void RunAll()
        {
            (SendOrPostCallback Callback, object? State)[] items;
            lock (Posts)
            {
                items = [.. Posts];
                Posts.Clear();
            }

            foreach (var (callback, state) in items)
            {
                callback(state);
            }
        }
    }
}
