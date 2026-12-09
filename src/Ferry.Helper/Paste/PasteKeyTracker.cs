namespace Ferry.Helper.Paste;

internal enum KeyAction
{
    Pass,
    SwallowNewPaste,
    SwallowRepeatOrUp,
}

/// <summary>
/// Makes one key press give one paste. Called on the hook thread only: plain fields, no locks, no allocations.
/// </summary>
internal sealed class PasteKeyTracker
{
    private bool _swallowing;
    private uint _swallowedKey;

    public KeyAction OnKey(uint vk, bool isUp, bool shouldSwallowIfDown)
    {
        if (_swallowing && vk == _swallowedKey)
        {
            if (isUp)
            {
                _swallowing = false;
            }

            return KeyAction.SwallowRepeatOrUp;
        }

        if (isUp || !shouldSwallowIfDown)
        {
            return KeyAction.Pass;
        }

        _swallowing = true;
        _swallowedKey = vk;
        return KeyAction.SwallowNewPaste;
    }
}
