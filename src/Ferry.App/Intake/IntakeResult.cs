using Ferry.Handoff;

namespace Ferry.App.Intake;

/// <summary>The verdict on a job from the helper: run it, or say why not.</summary>
public abstract record IntakeResult
{
    private IntakeResult()
    {
    }

    /// <summary>The job to run, with its sources and target normalised exactly as they were checked.</summary>
    public sealed record Accepted(HandoffJob Job) : IntakeResult;

    public sealed record Refused(string Reason) : IntakeResult;
}
