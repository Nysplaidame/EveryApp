using System.Windows.Threading;
using EveryApp.Core.FileSystem;
using EveryApp.Core.Jobs;
using EveryApp.Core.Scheduling;
using EveryApp.Core.Settings;
using Ferry.Engine;
using Ferry.Handoff;
using Serilog;

namespace Ferry.App.Copy;

/// <summary>
/// Runs one accepted paste job with the engine, unchanged. The engine runs on a thread-pool thread (waiting for a drive can block for
/// seconds); its progress reaches the window through <see cref="LatestProgress"/>, taken about 10 times a second on the window's thread.
/// Call from the window's thread.
/// </summary>
public static class JobRunner
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// The command line's defaults: verify on, ask when a file already exists, retry unreadable files then skip and list them. A folder
    /// pasted into itself (also through a short name, junction, subst drive or \\localhost share) is refused by the engine's own pre-flight
    /// check, which compares on-disk identity; that comes back as a blocked result and the window shows it as failed.
    /// </summary>
    public static CopyOptions DefaultOptions { get; } = new()
    {
        Verify = true,
        IfExists = ConflictRule.Ask,
        IfUnreadable = FailureRule.RetryThenSkipAndList,
    };

    /// <summary>Runs the job and shows how it ended. Returns true only for a clean, complete finish (what the helper is told).</summary>
    public static async Task<bool> RunAsync(
        HandoffJob job, CopyJobViewModel view, IConflictResolver resolver, PauseGate pause, ILogger? log, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(pause);

        var latest = new LatestProgress();
        var timer = new DispatcherTimer(ProgressInterval, DispatcherPriority.Background, (_, _) => ApplyLatest(latest, view), Dispatcher.CurrentDispatcher);
        timer.Start();
        try
        {
            var mode = job.Mode == HandoffMode.Move ? CopyMode.Move : CopyMode.Copy;
            log?.Information("Paste job {JobId} started: {Mode}, {Count} items", job.JobId, mode, job.Sources.Count);
            var result = await Task.Run(
                () =>
                {
                    var copier = new TreeCopier(new WindowsFileSystem(), new DriveAwareScheduler(new WindowsDeviceResolver()), resolver, AppPaths.Jobs);
                    return copier.RunAsync(job.JobId, job.Sources, job.Target, mode, DefaultOptions, pause, latest, ct);
                },
                CancellationToken.None).ConfigureAwait(true);

            ApplyLatest(latest, view);
            LogResult(log, job.JobId, result);
            view.Finish(result);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            log?.Information("Paste job {JobId} cancelled", job.JobId);
            view.MarkCancelled();
        }
#pragma warning disable CA1031 // Last-resort boundary for the engine: show a plain failure and tell the helper, never leave a hidden process.
        catch (Exception ex)
        {
            log?.Error("Paste job {JobId} stopped unexpectedly: {ErrorType}", job.JobId, ex.GetType().Name);
            view.Fail(Strings.FailedUnexpected);
        }
#pragma warning restore CA1031
        finally
        {
            timer.Stop();
        }

        return view.IsComplete;
    }

    private static void ApplyLatest(LatestProgress latest, CopyJobViewModel view)
    {
        if (latest.Take() is { } progress)
        {
            view.Apply(progress);
        }
    }

    /// <summary>
    /// Writes how the job ended. Never a path or a message that may hold one (spec section 14: logs are scrubbed of personal paths);
    /// only the kind of each problem and counts.
    /// </summary>
    public static void LogResult(ILogger? log, Guid jobId, CopyResult result)
    {
        if (log is null)
        {
            return;
        }

        foreach (var issue in result.PreflightIssues)
        {
            log.Warning("Paste job {JobId}: a pre-flight check failed: {Code}", jobId, issue.Code);
        }

        foreach (var problem in result.Problems)
        {
            log.Warning("Paste job {JobId}: an item failed: {Kind}", jobId, problem.Kind);
        }

        if (result.MoreProblems > 0)
        {
            log.Warning("Paste job {JobId}: {Count} more problems were found", jobId, result.MoreProblems);
        }

        log.Information(
            "Paste job {JobId} finished: copied {Copied}, skipped {Skipped}, failed {Failed}, all verified {Verified}",
            jobId, result.Copied, result.Skipped, result.Failed, result.AllVerified);
    }
}
