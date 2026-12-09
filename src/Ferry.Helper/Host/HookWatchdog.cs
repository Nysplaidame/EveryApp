namespace Ferry.Helper.Host;

/// <summary>
/// Windows quietly removes a low-level keyboard hook that is too slow, and says nothing. The hook thread checks every
/// five seconds: if the PC has seen input more than a second after the hook's last call, the hook is put back.
/// </summary>
internal static class HookWatchdog
{
    /// <summary>How often the hook thread runs the check.</summary>
    internal const uint CheckEveryMs = 5000;

    /// <summary>Input this much newer than the hook's last call means the hook is gone.</summary>
    internal const int AllowedGapMs = 1000;

    /// <summary>
    /// True when the last input is more than a second newer than the hook's last call. Both are 32-bit tick counts;
    /// the difference is taken with wrap-around and read as signed, so a call newer than the last input (the usual
    /// case after a key press) never asks for a reinstall, and the 49.7-day wrap is handled.
    /// </summary>
    public static bool NeedsReinstall(uint lastInputTick, uint lastCallbackTick) =>
        unchecked((int)(lastInputTick - lastCallbackTick)) > AllowedGapMs;
}
