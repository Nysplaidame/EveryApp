namespace Ferry.Helper.Paste;

internal enum KeyAction
{
    Pass,
    SwallowNewPaste,
    SwallowRepeatOrUp,
}

/// <summary>
/// Makes one key press give one paste. The low-level hook has no auto-repeat flag, so every V and Insert key-down is
/// remembered (passed or swallowed): only the first down since the last up can start a paste, and repeats keep that
/// first decision. Called on the hook thread only: plain fields, no locks, no allocations.
/// </summary>
internal sealed class PasteKeyTracker
{
    private const uint VkV = 0x56;
    private const uint VkInsert = 0x2D;

    /// <summary>
    /// A held key repeats at least about once a second. If a key-up is lost (screen lock, UAC, hook briefly removed),
    /// a down after more than this many milliseconds is treated as a new press instead of a repeat.
    /// </summary>
    internal const uint RepeatGapMs = 1500;

    private bool _vDown;
    private bool _vSwallowed;
    private uint _vLastMs;

    private bool _insertDown;
    private bool _insertSwallowed;
    private uint _insertLastMs;

    /// <param name="timeMs">The hook's own event time (KBDLLHOOKSTRUCT.time); wrap-around is handled.</param>
    public KeyAction OnKey(uint vk, bool isUp, bool shouldSwallowIfDown, uint timeMs)
    {
        if (vk == VkV)
        {
            return Step(ref _vDown, ref _vSwallowed, ref _vLastMs, isUp, shouldSwallowIfDown, timeMs);
        }

        if (vk == VkInsert)
        {
            return Step(ref _insertDown, ref _insertSwallowed, ref _insertLastMs, isUp, shouldSwallowIfDown, timeMs);
        }

        return KeyAction.Pass;
    }

    private static KeyAction Step(ref bool down, ref bool swallowed, ref uint lastMs, bool isUp, bool shouldSwallowIfDown, uint timeMs)
    {
        if (isUp)
        {
            var wasSwallowed = down && swallowed;
            down = false;
            swallowed = false;
            return wasSwallowed ? KeyAction.SwallowRepeatOrUp : KeyAction.Pass;
        }

        if (down && unchecked(timeMs - lastMs) <= RepeatGapMs)
        {
            lastMs = timeMs;
            return swallowed ? KeyAction.SwallowRepeatOrUp : KeyAction.Pass;
        }

        down = true;
        lastMs = timeMs;
        swallowed = shouldSwallowIfDown;
        return swallowed ? KeyAction.SwallowNewPaste : KeyAction.Pass;
    }
}
