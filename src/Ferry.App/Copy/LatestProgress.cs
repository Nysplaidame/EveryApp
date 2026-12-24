using Ferry.Engine;

namespace Ferry.App.Copy;

/// <summary>
/// The engine's progress sink for the window. The engine reports from copy threads many times a second; this only keeps the newest report
/// (never blocking a copy thread), and the window takes it on a timer, so the screen updates at most about 10 times a second.
/// </summary>
public sealed class LatestProgress : IProgress<JobProgress>
{
    private JobProgress? _latest;

    public void Report(JobProgress value) => Volatile.Write(ref _latest, value);

    /// <summary>The newest report since the last call, or null when there is none.</summary>
    public JobProgress? Take() => Interlocked.Exchange(ref _latest, null);
}
