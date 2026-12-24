using Ferry.Helper.Paste;

namespace Ferry.Helper.Tests;

public class PasteRulesTests
{
    private const uint VkV = 0x56;
    private const uint VkInsert = 0x2D;

    private static KeyFacts CtrlV() => new(
        VirtualKey: VkV, Ctrl: true, Shift: false, Alt: false, Win: false, Injected: false,
        Foreground: ForegroundKind.ExplorerWindow, ExplorerProcessTrusted: true, FocusInFolderView: true,
        FocusIsEdit: false, CatchingOn: true, BypassOnce: false, SnapshotSequence: 7, CurrentSequence: 7,
        SnapshotHasFiles: true, DropEffect: 1);

    [Fact]
    public void Swallows_ctrl_v_in_folder_view_with_current_file_snapshot() =>
        Assert.True(PasteRules.ShouldSwallow(CtrlV()));

    [Fact]
    public void Swallows_shift_insert() =>
        Assert.True(PasteRules.ShouldSwallow(CtrlV() with { VirtualKey = VkInsert, Ctrl = false, Shift = true }));

    [Theory]
    [InlineData("Injected")]
    [InlineData("Alt")] // AltGr = Ctrl+Alt
    [InlineData("Win")]
    [InlineData("Shift")] // Ctrl+Shift+V is quick paste: not this round
    [InlineData("ForegroundOther")]
    [InlineData("UntrustedExplorer")]
    [InlineData("NotInFolderView")]
    [InlineData("EditFocus")]
    [InlineData("CatchingOff")]
    [InlineData("BypassOnce")]
    [InlineData("StaleSnapshot")]
    [InlineData("NoFiles")]
    [InlineData("LinkOnlyEffect")]
    [InlineData("WorkerBusy")]
    public void Passes_when(string condition)
    {
        var f = condition switch
        {
            "Injected" => CtrlV() with { Injected = true },
            "Alt" => CtrlV() with { Alt = true },
            "Win" => CtrlV() with { Win = true },
            "Shift" => CtrlV() with { Shift = true },
            "ForegroundOther" => CtrlV() with { Foreground = ForegroundKind.Other },
            "UntrustedExplorer" => CtrlV() with { ExplorerProcessTrusted = false },
            "NotInFolderView" => CtrlV() with { FocusInFolderView = false },
            "EditFocus" => CtrlV() with { FocusIsEdit = true },
            "CatchingOff" => CtrlV() with { CatchingOn = false },
            "BypassOnce" => CtrlV() with { BypassOnce = true },
            "StaleSnapshot" => CtrlV() with { SnapshotSequence = 6 },
            "NoFiles" => CtrlV() with { SnapshotHasFiles = false },
            "LinkOnlyEffect" => CtrlV() with { DropEffect = 4 },
            "WorkerBusy" => CtrlV() with { WorkerBusy = true }, // a paste is still running: Explorer gets the key
            _ => throw new ArgumentOutOfRangeException(nameof(condition)),
        };

        Assert.False(PasteRules.ShouldSwallow(f));
    }

    [Fact]
    public void Worker_is_not_busy_unless_said_so() =>
        Assert.False(CtrlV().WorkerBusy);

    [Fact]
    public void Move_effect_and_missing_effect_are_allowed()
    {
        Assert.True(PasteRules.ShouldSwallow(CtrlV() with { DropEffect = 2 }));
        Assert.True(PasteRules.ShouldSwallow(CtrlV() with { DropEffect = null }));
    }

    [Fact]
    public void Desktop_counts_as_a_folder_surface() =>
        Assert.True(PasteRules.ShouldSwallow(CtrlV() with { Foreground = ForegroundKind.Desktop }));

    [Fact]
    public void Plain_v_is_not_a_paste_chord() =>
        Assert.False(PasteRules.IsPasteChord(CtrlV() with { Ctrl = false }));

    [Fact]
    public void Copy_and_link_effect_is_allowed() =>
        Assert.True(PasteRules.ShouldSwallow(CtrlV() with { DropEffect = 3 }));

    [Fact]
    public void Ctrl_insert_is_not_a_paste_chord() =>
        Assert.False(PasteRules.IsPasteChord(CtrlV() with { VirtualKey = VkInsert }));
}
