using Ferry.Handoff;
using Ferry.Helper.Host;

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
}
