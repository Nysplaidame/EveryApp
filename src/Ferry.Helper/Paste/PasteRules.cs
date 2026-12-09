namespace Ferry.Helper.Paste;

/// <summary>Where the keyboard focus is, as far as the hook can tell.</summary>
internal enum ForegroundKind
{
    Other,
    ExplorerWindow,
    Desktop,
}

/// <summary>
/// Everything the hook knows about one key press. Filled by assigning a whole new value. <c>WorkerBusy</c> is true
/// while the paste worker is handling an earlier press.
/// </summary>
internal readonly record struct KeyFacts(
    uint VirtualKey,
    bool Ctrl,
    bool Shift,
    bool Alt,
    bool Win,
    bool Injected,
    ForegroundKind Foreground,
    bool ExplorerProcessTrusted,
    bool FocusInFolderView,
    bool FocusIsEdit,
    bool CatchingOn,
    bool BypassOnce,
    uint SnapshotSequence,
    uint CurrentSequence,
    bool SnapshotHasFiles,
    uint? DropEffect,
    bool WorkerBusy = false);

/// <summary>The pure decisions behind the Ctrl+V hook. No Windows calls here, so they are easy to test.</summary>
internal static class PasteRules
{
    private const uint VkV = 0x56;
    private const uint VkInsert = 0x2D;
    private const uint DropEffectCopy = 1;
    private const uint DropEffectMove = 2;

    /// <summary>Ctrl+V, or Shift+Insert, with no other modifier.</summary>
    public static bool IsPasteChord(in KeyFacts f) =>
        (f.VirtualKey == VkV && f.Ctrl && !f.Shift && !f.Alt && !f.Win)
        || (f.VirtualKey == VkInsert && f.Shift && !f.Ctrl && !f.Alt && !f.Win);

    /// <summary>True when Ferry should take this paste instead of letting Explorer have it.</summary>
    public static bool ShouldSwallow(in KeyFacts f) =>
        IsPasteChord(in f)
        && !f.Injected
        && f.Foreground != ForegroundKind.Other
        && f.ExplorerProcessTrusted
        && f.FocusInFolderView
        && !f.FocusIsEdit
        && f.CatchingOn
        && !f.BypassOnce
        && !f.WorkerBusy // a paste is still running (a copy, a Windows dialog): Explorer gets the key, nothing queues up
        && f.SnapshotSequence == f.CurrentSequence
        && f.SnapshotHasFiles
        && EffectAllowed(f.DropEffect);

    // No effect on the clipboard means a plain copy.
    private static bool EffectAllowed(uint? effect) =>
        effect is null || (effect.Value & (DropEffectCopy | DropEffectMove)) != 0;
}
