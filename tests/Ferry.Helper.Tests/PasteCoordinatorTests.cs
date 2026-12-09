using Ferry.Handoff;
using Ferry.Helper.Host;
using Ferry.Helper.Jobs;
using Ferry.Helper.Paste;

namespace Ferry.Helper.Tests;

public class PasteCoordinatorTests
{
    [Fact]
    public void Empties_clipboard_only_after_a_complete_move_with_unchanged_sequence()
    {
        var complete = new HandoffReply(HandoffReplyKind.Completed, Complete: true);
        var incomplete = new HandoffReply(HandoffReplyKind.Completed, Complete: false);

        // The only case that empties: a move, completed, complete, nothing copied since.
        Assert.True(PasteCoordinator.ShouldEmptyClipboard(move: true, complete, pastedSequence: 7, currentSequence: 7));

        // A copy never empties.
        Assert.False(PasteCoordinator.ShouldEmptyClipboard(move: false, complete, 7, 7));
        Assert.False(PasteCoordinator.ShouldEmptyClipboard(move: false, complete, 7, 8));
        Assert.False(PasteCoordinator.ShouldEmptyClipboard(move: false, incomplete, 7, 7));
        Assert.False(PasteCoordinator.ShouldEmptyClipboard(move: false, null, 7, 7));

        // A move that did not finish cleanly, or whose clipboard changed since, keeps the clipboard.
        Assert.False(PasteCoordinator.ShouldEmptyClipboard(move: true, incomplete, 7, 7));
        Assert.False(PasteCoordinator.ShouldEmptyClipboard(move: true, incomplete, 7, 8));
        Assert.False(PasteCoordinator.ShouldEmptyClipboard(move: true, complete, 7, 8));

        // No reply (the pipe closed first) keeps the clipboard.
        Assert.False(PasteCoordinator.ShouldEmptyClipboard(move: true, null, 7, 7));

        // Complete=true on a reply that is not Completed means nothing.
        var notCompleted = new HandoffReply(HandoffReplyKind.Go, Complete: true);
        Assert.False(PasteCoordinator.ShouldEmptyClipboard(move: true, notCompleted, 7, 7));
    }

    private sealed class Rig : IDisposable
    {
        private readonly string _logDirectory = Path.Combine(Path.GetTempPath(), "ferry-helper-test-" + Guid.NewGuid().ToString("N"));
        private readonly HelperLog _log;
        public PasteQueue Queue { get; } = new();
        public PasteSwitches Switches { get; } = new();
        public PasteCoordinator Coordinator { get; }
        public uint CurrentSequence { get; set; } = 5;
        public int StockCalls;
        public int LaunchCalls;
        public int Notices;
        public bool StockResult = true;
        public int FindCalls;
        /// <summary>The worker's clock (Stopwatch ticks). Presses are stamped with it, so by default none is old.</summary>
        public long Clock = 1_000_000;
        /// <summary>When set, reading the clock throws: an exception that escapes Handle's own catch.</summary>
        public bool ClockFails;
        public Func<LaunchResult> LaunchResult { get; set; } = () => new LaunchResult(LaunchOutcome.FallBack, "the copy window could not be started", Task.FromResult<HandoffReply?>(null));
        /// <summary>The fake target's file-system path; null is a virtual folder (like This PC).</summary>
        public string? TargetPath { get; set; }

        // The coordinator's worker thread is already running, and it is the queue's only reader. Tests must not call
        // Wake: they drive Drain themselves. The target is a fake: no shell call is made anywhere in these tests.
        public Rig()
        {
            _log = HelperLog.StartIn(_logDirectory);
            Coordinator = new PasteCoordinator(
                Queue,
                Switches,
                _ => { Interlocked.Increment(ref LaunchCalls); return LaunchResult(); },
                () => Interlocked.Increment(ref Notices),
                _log)
            {
                FindTarget = _ => { Interlocked.Increment(ref FindCalls); return PasteTargetHandle.Fake(TargetPath); },
                Now = () => ClockFails ? throw new InvalidOperationException("C:\\secret\\path") : Clock,
                ClipboardSequence = () => CurrentSequence,
                RunStockPaste = (_, _, _, _) => { Interlocked.Increment(ref StockCalls); return StockResult; },
            };
        }

        public void Press(uint snapshotSequence)
        {
            var snapshot = new ClipboardSnapshot(snapshotSequence, [Path.Combine(Path.GetTempPath(), "a.txt")], 1);
            Queue.TryEnqueue(new PasteRequest { Kind = ForegroundKind.ExplorerWindow, Snapshot = snapshot, QueuedAt = Clock });
        }

        /// <summary>Everything the log has written so far.</summary>
        public string LogText()
        {
            _log.FlushNow();
            var text = new System.Text.StringBuilder();
            foreach (string file in Directory.EnumerateFiles(_logDirectory))
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                text.Append(reader.ReadToEnd());
            }
            return text.ToString();
        }

        public void Dispose()
        {
            Coordinator.Dispose();
            _log.Dispose();
            try { Directory.Delete(_logDirectory, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void Windows_paste_runs_when_the_clipboard_is_unchanged()
    {
        using var rig = new Rig();
        rig.Press(snapshotSequence: 5);
        rig.Coordinator.Drain();

        Assert.Equal(1, rig.StockCalls);
        Assert.Equal(0, rig.Notices);
    }

    [Fact]
    public void Windows_paste_is_not_run_when_the_clipboard_changed_after_the_key_was_swallowed()
    {
        using var rig = new Rig();
        rig.Press(snapshotSequence: 5);
        rig.CurrentSequence = 6; // the user copied something else while the worker was busy
        rig.Coordinator.Drain();

        Assert.Equal(0, rig.StockCalls);
        Assert.Equal(1, rig.Notices);
        Assert.True(rig.Switches.BypassActive(Environment.TickCount));
    }

    [Fact]
    public void Windows_paste_after_a_copy_window_fallback_is_not_run_when_the_clipboard_changed()
    {
        using var rig = new Rig { TargetPath = Path.GetTempPath() };
        rig.Press(snapshotSequence: 5);
        rig.CurrentSequence = 9;
        rig.Coordinator.Drain();

        Assert.Equal(1, rig.LaunchCalls); // the job carries its own paths: the launch is unaffected
        Assert.Equal(0, rig.StockCalls);
        Assert.Equal(1, rig.Notices);
    }

    [Fact]
    public void Presses_queued_behind_a_failed_one_are_discarded()
    {
        using var rig = new Rig { StockResult = false };
        rig.Press(5);
        rig.Press(5);
        rig.Press(5);
        rig.Coordinator.Drain();

        Assert.Equal(1, rig.StockCalls); // only the first press ran
        Assert.Equal(1, rig.Notices);
        Assert.Equal(2, rig.Coordinator.DiscardedPresses);
        Assert.False(rig.Queue.TryDequeue(out _));
    }

    [Fact]
    public void Presses_queued_behind_a_clipboard_change_failure_are_discarded()
    {
        using var rig = new Rig();
        rig.Press(5);
        rig.Press(6);
        rig.CurrentSequence = 7;
        rig.Coordinator.Drain();

        Assert.Equal(0, rig.StockCalls);
        Assert.Equal(1, rig.Notices);
        Assert.Equal(1, rig.Coordinator.DiscardedPresses);
    }

    [Fact]
    public void Presses_are_all_handled_when_none_fail()
    {
        using var rig = new Rig();
        rig.Press(5);
        rig.Press(5);
        rig.Coordinator.Drain();

        Assert.Equal(2, rig.StockCalls);
        Assert.Equal(0, rig.Coordinator.DiscardedPresses);
    }

    [Theory]
    [InlineData(0L, false)]
    [InlineData(1_999L, false)]
    [InlineData(2_000L, false)] // exactly the limit still runs
    [InlineData(2_001L, true)]
    [InlineData(60_000L, true)]
    [InlineData(-1L, true)]     // stamped "in the future": not to be trusted
    public void Press_age_over_the_limit_is_stale(long ageMs, bool stale)
    {
        const long frequency = 10_000_000; // Stopwatch ticks per second on most PCs
        long queuedAt = 123_456_789;
        Assert.Equal(stale, PasteCoordinator.IsStale(queuedAt, queuedAt + ageMs * frequency / 1000, frequency));
    }

    [Fact]
    public void Press_age_survives_the_tick_counter_wrapping()
    {
        const long frequency = 10_000_000;
        long queuedAt = long.MaxValue - frequency / 2; // half a second before the wrap
        long fresh = unchecked(queuedAt + frequency);   // one second later, past the wrap
        long old = unchecked(queuedAt + 3 * frequency); // three seconds later, past the wrap

        Assert.False(PasteCoordinator.IsStale(queuedAt, fresh, frequency));
        Assert.True(PasteCoordinator.IsStale(queuedAt, old, frequency));
    }

    [Fact]
    public void An_old_press_is_dropped_without_looking_up_a_target_or_pasting()
    {
        using var rig = new Rig { TargetPath = Path.GetTempPath() };
        rig.Press(5);
        rig.Clock += 3 * System.Diagnostics.Stopwatch.Frequency; // the worker gets to it three seconds later
        rig.Coordinator.Drain();

        Assert.Equal(0, rig.FindCalls);
        Assert.Equal(0, rig.LaunchCalls);
        Assert.Equal(0, rig.StockCalls);
        Assert.Equal(1, rig.Coordinator.StalePresses);
        Assert.Equal(1, rig.Notices); // it was swallowed, so the user is told to press again
        Assert.True(rig.Switches.BypassActive(Environment.TickCount));
    }

    [Fact]
    public void Worker_is_busy_while_it_handles_a_press_and_not_after()
    {
        using var rig = new Rig { TargetPath = Path.GetTempPath() };
        bool busyDuringLaunch = false;
        rig.LaunchResult = () =>
        {
            busyDuringLaunch = rig.Coordinator.Busy;
            return new LaunchResult(LaunchOutcome.FallBack, "the copy window could not be started", Task.FromResult<HandoffReply?>(null));
        };
        Assert.False(rig.Coordinator.Busy);

        rig.Press(5);
        rig.Coordinator.Drain();

        Assert.True(busyDuringLaunch);
        Assert.False(rig.Coordinator.Busy);
    }

    [Fact]
    public void Worker_is_not_busy_after_a_press_that_threw()
    {
        using var rig = new Rig { TargetPath = Path.GetTempPath() };
        rig.LaunchResult = () => throw new InvalidOperationException("test");
        rig.Press(5);
        rig.Coordinator.Drain();

        Assert.False(rig.Coordinator.Busy);
    }

    [Fact]
    public void A_wake_that_throws_is_logged_by_type_without_the_message()
    {
        using var rig = new Rig { ClockFails = true };
        rig.Press(5);

        rig.Coordinator.OnWake(); // must not throw: the window procedure is native code's caller

        string log = rig.LogText();
        Assert.Contains("ERR paste worker: unexpected error: InvalidOperationException", log, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", log, StringComparison.Ordinal);
    }
}
