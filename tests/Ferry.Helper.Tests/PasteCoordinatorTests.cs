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
                FindTarget = _ => PasteTargetHandle.Fake(TargetPath),
                ClipboardSequence = () => CurrentSequence,
                RunStockPaste = (_, _, _, _) => { Interlocked.Increment(ref StockCalls); return StockResult; },
            };
        }

        public void Press(uint snapshotSequence)
        {
            var snapshot = new ClipboardSnapshot(snapshotSequence, [Path.Combine(Path.GetTempPath(), "a.txt")], 1);
            Queue.TryEnqueue(new PasteRequest { Kind = ForegroundKind.ExplorerWindow, Snapshot = snapshot });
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
}
