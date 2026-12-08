using System.IO;
using System.IO.Pipes;
using System.Windows;
using EveryApp.Core.Power;
using Ferry.App.Intake;
using Ferry.Handoff;

namespace Ferry.App;

public partial class App : Application
{
    private const int ExitBadStart = 2;
    private const int ExitElevated = 3;
    private const int ExitRefused = 4;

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

        HandoffChannel? channel = null;
        HandoffJob job;
        try
        {
            channel = new HandoffChannel(
                new AnonymousPipeClientStream(PipeDirection.In, args.HandoffIn),
                new AnonymousPipeClientStream(PipeDirection.Out, args.HandoffOut));
            job = channel.ReadJob();
        }
        catch (Exception ex) when (ex is HandoffException or IOException or ArgumentException or EndOfStreamException or UnauthorizedAccessException)
        {
            channel?.Dispose();
            Shutdown(ExitBadStart);
            return;
        }

        if (JobIntake.Check(job) is IntakeResult.Refused refused)
        {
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
        }

        _ = RunAsync(job, channel);
    }

    private async Task RunAsync(HandoffJob job, HandoffChannel channel)
    {
        using var owned = channel;
        try
        {
            // Task 12: show the copy window here, before SendReady.
            channel.SendReady();
            if (!await channel.WaitForGoAsync(CancellationToken.None))
            {
                // Task 12: close the window. Nothing is copied when the helper does not say go.
                Shutdown(0);
                return;
            }

            StartJob(job, channel);
        }
        catch (IOException)
        {
            Shutdown(ExitBadStart);
        }
    }

    /// <summary>Seam for Task 12: run the copy with the engine and report back with <see cref="HandoffChannel.TrySendCompleted"/>.</summary>
    private void StartJob(HandoffJob job, HandoffChannel channel)
    {
        _ = job;
        _ = channel;
        Shutdown(0);
    }
}
