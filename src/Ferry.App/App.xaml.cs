using System.IO;
using System.IO.Pipes;
using System.Windows;
using EveryApp.Core.FileSystem;
using EveryApp.Core.Jobs;
using EveryApp.Core.Logging;
using EveryApp.Core.Power;
using EveryApp.Core.Settings;
using Ferry.App.Conflicts;
using Ferry.App.Copy;
using Ferry.App.Intake;
using Ferry.Engine;
using Ferry.Handoff;
using Serilog;

namespace Ferry.App;

public partial class App : Application
{
    private const int ExitBadStart = 2;
    private const int ExitElevated = 3;
    private const int ExitRefused = 4;
    private const int ExitUnexpected = 10;
    private static readonly TimeSpan JobReadLimit = TimeSpan.FromSeconds(10);

    private ILogger? _log;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // The window is only ever started by the helper, so anything unexpected exits quietly.
        if (ProcessElevation.IsElevated())
        {
            MessageBox.Show(Strings.ElevatedRefusal, Strings.AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(ExitElevated);
            return;
        }

        StartupArguments? args = StartupArguments.Parse(e.Args);
        if (args is null)
        {
            Shutdown(ExitBadStart);
            return;
        }

        // The pipe ends must not pass to anything this window starts (the "open folder" button starts explorer.exe, which inherits them).
        if (!HandleInheritance.TryClear(args.HandoffIn) || !HandleInheritance.TryClear(args.HandoffOut))
        {
            Shutdown(ExitBadStart);
            return;
        }

        HandoffChannel? channel = null;
        HandoffJob job;
        try
        {
            channel = new HandoffChannel(
                new AnonymousPipeClientStream(PipeDirection.In, args.HandoffIn),
                new AnonymousPipeClientStream(PipeDirection.Out, args.HandoffOut));
            job = channel.ReadJob(JobReadLimit);
        }
        catch (TimeoutException)
        {
            // No complete job in time: show nothing and reply nothing (the helper falls back by itself). The stuck read ends with the process.
            Shutdown(ExitBadStart);
            return;
        }
        catch (Exception ex) when (ex is HandoffException or IOException or ArgumentException or EndOfStreamException or UnauthorizedAccessException)
        {
            channel?.Dispose();
            Shutdown(ExitBadStart);
            return;
        }

        switch (JobIntake.Check(job))
        {
            case IntakeResult.Refused refused:
                try
                {
                    channel.SendRefused(refused.Reason);
                }
                catch (IOException)
                {
                    // The helper is already gone; there is nobody to tell.
                }

                channel.Dispose();
                Shutdown(ExitRefused);
                return;
            case IntakeResult.Accepted accepted:
                // From here on only the normalised paths that were checked are used.
                _ = RunAsync(accepted.Job, channel);
                return;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_log is not null)
        {
            LogSetup.Close(_log);
        }

        base.OnExit(e);
    }

    private async Task RunAsync(HandoffJob job, HandoffChannel channel)
    {
        using var owned = channel;
        try
        {
            var mode = job.Mode == HandoffMode.Move ? CopyMode.Move : CopyMode.Copy;
            var pause = new PauseGate();
            using var cancel = new CancellationTokenSource();
            var view = new CopyJobViewModel(mode, job.Sources, job.Target, pause, cancel, new ExplorerFolderOpener());

            // Made on this (the window's) thread, so its changes are raised here.
            var queue = new ConflictPromptQueue(new WindowsFileSystem());
            var window = new CopyWindow(view, new ConflictPromptViewModel(queue, mode == CopyMode.Move));
            window.Closed += (_, _) => Shutdown(0);
            window.Show(); // shown before Ready, so the helper only lets go of the paste once the window is up

            channel.SendReady();
            if (!await channel.WaitForGoAsync(CancellationToken.None).ConfigureAwait(true))
            {
                // Nothing is copied when the helper does not say go.
                window.CloseWithoutGo();
                Shutdown(0);
                return;
            }

            await StartJobAsync(job, channel, window, view, queue, pause, cancel.Token).ConfigureAwait(true);
        }
        catch (IOException)
        {
            Shutdown(ExitBadStart);
        }
#pragma warning disable CA1031 // Last-resort boundary: Shutdown mode is explicit, so an escaped exception would leave a hidden process.
        catch (Exception ex)
        {
            _log?.Error("Ferry window stopped unexpectedly: {ErrorType}", ex.GetType().Name);
            channel.TrySendCompleted(false); // harmless if go never arrived
            Shutdown(ExitUnexpected);
        }
#pragma warning restore CA1031
    }

    /// <summary>Runs the copy with the engine, then tells the helper whether every item finished with no problems.</summary>
    private async Task StartJobAsync(
        HandoffJob job, HandoffChannel channel, CopyWindow window, CopyJobViewModel view, ConflictPromptQueue queue, PauseGate pause, CancellationToken ct)
    {
        var complete = false;
        if (!view.IsEnded) // cancelled in the moment before go: nothing is copied
        {
            try
            {
                _log = LogSetup.Create("ferry-window");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log = null; // a log that can't be opened never stops the copy
            }

            window.JobStarted();
            complete = await JobRunner.RunAsync(job, view, queue, pause, _log, ct).ConfigureAwait(true);
        }

        channel.TrySendCompleted(complete);
        window.JobEnded();
    }
}
