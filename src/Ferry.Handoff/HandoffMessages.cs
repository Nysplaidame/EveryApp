namespace Ferry.Handoff;

/// <summary>What the copy window does with the sources.</summary>
public enum HandoffMode
{
    Copy,
    Move,
}

/// <summary>The paste job the tray helper sends to the copy window.</summary>
public sealed record HandoffJob(int Version, Guid JobId, HandoffMode Mode, IReadOnlyList<string> Sources, string Target);

/// <summary>What the copy window answers.</summary>
public enum HandoffReplyKind
{
    Ready,
    Refused,
    Go,
    Completed,
}

/// <summary>A reply from the copy window. <paramref name="Complete"/> means every item finished with no problems; it is only meaningful on <see cref="HandoffReplyKind.Completed"/>.</summary>
public sealed record HandoffReply(HandoffReplyKind Kind, string? Reason = null, bool Complete = false);
