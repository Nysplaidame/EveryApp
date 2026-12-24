using Ferry.Handoff;

namespace Ferry.Helper.Jobs;

/// <summary>Whether the copy window took the job.</summary>
internal enum LaunchOutcome
{
    /// <summary>The window said ready and was told go: the job is the window's now, and the helper never pastes it.</summary>
    Committed,

    /// <summary>The window did not take the job: the helper runs Windows' own paste instead.</summary>
    FallBack,
}

/// <summary>
/// The result of one launch. <paramref name="Completion"/> resolves to the window's <c>Completed</c> reply, or null if
/// the pipe closes first; it never throws, and it is only meaningful when <see cref="LaunchOutcome.Committed"/>.
/// </summary>
internal sealed record LaunchResult(LaunchOutcome Outcome, string? Reason, Task<HandoffReply?> Completion);
