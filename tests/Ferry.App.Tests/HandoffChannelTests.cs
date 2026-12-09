using System.IO;
using System.IO.Pipes;
using Ferry.App.Intake;
using Ferry.Handoff;

namespace Ferry.App.Tests;

public class HandoffChannelTests
{
    private static (AnonymousPipeServerStream Server, AnonymousPipeClientStream Client) Pipe(PipeDirection serverDirection)
    {
        var server = new AnonymousPipeServerStream(serverDirection, HandleInheritability.None);
        var client = new AnonymousPipeClientStream(
            serverDirection == PipeDirection.In ? PipeDirection.Out : PipeDirection.In,
            server.ClientSafePipeHandle);
        return (server, client);
    }

    [Fact]
    public async Task Wait_for_go_is_false_when_helper_closes_first()
    {
        var (helperOut, appIn) = Pipe(PipeDirection.Out);
        var (helperIn, appOut) = Pipe(PipeDirection.In);
        using var channel = new Disposables(helperOut, appIn, helperIn, appOut);
        var ch = new HandoffChannel(appIn, appOut);

        helperOut.Dispose();

        Assert.False(await ch.WaitForGoAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Wait_for_go_is_true_only_for_go()
    {
        var (helperOut, appIn) = Pipe(PipeDirection.Out);
        var (helperIn, appOut) = Pipe(PipeDirection.In);
        using var all = new Disposables(helperOut, appIn, helperIn, appOut);
        var ch = new HandoffChannel(appIn, appOut);

        HandoffCodec.WriteReply(helperOut, new HandoffReply(HandoffReplyKind.Go));

        Assert.True(await ch.WaitForGoAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Wait_for_go_is_false_for_other_replies()
    {
        var (helperOut, appIn) = Pipe(PipeDirection.Out);
        var (helperIn, appOut) = Pipe(PipeDirection.In);
        using var all = new Disposables(helperOut, appIn, helperIn, appOut);
        var ch = new HandoffChannel(appIn, appOut);

        HandoffCodec.WriteReply(helperOut, new HandoffReply(HandoffReplyKind.Refused, "no"));

        Assert.False(await ch.WaitForGoAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Wait_for_go_is_false_for_a_malformed_message()
    {
        var (helperOut, appIn) = Pipe(PipeDirection.Out);
        var (helperIn, appOut) = Pipe(PipeDirection.In);
        using var all = new Disposables(helperOut, appIn, helperIn, appOut);
        var ch = new HandoffChannel(appIn, appOut);

        helperOut.Write([0xFF, 0xFF, 0xFF, 0x7F]);
        helperOut.Flush();

        Assert.False(await ch.WaitForGoAsync(CancellationToken.None));
    }

    [Fact]
    public void Read_job_with_a_limit_times_out_when_nothing_is_sent()
    {
        var (helperOut, appIn) = Pipe(PipeDirection.Out);
        var (helperIn, appOut) = Pipe(PipeDirection.In);
        using var all = new Disposables(helperOut, appIn, helperIn, appOut);
        var ch = new HandoffChannel(appIn, appOut);

        var started = System.Diagnostics.Stopwatch.StartNew();
        Assert.Throws<TimeoutException>(() => ch.ReadJob(TimeSpan.FromMilliseconds(200)));

        Assert.True(started.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Read_job_with_a_limit_times_out_on_a_half_sent_job()
    {
        var (helperOut, appIn) = Pipe(PipeDirection.Out);
        var (helperIn, appOut) = Pipe(PipeDirection.In);
        using var all = new Disposables(helperOut, appIn, helperIn, appOut);
        var ch = new HandoffChannel(appIn, appOut);

        helperOut.Write([0x10, 0x00]);
        helperOut.Flush();

        Assert.Throws<TimeoutException>(() => ch.ReadJob(TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public void Read_job_with_a_limit_returns_a_job_that_arrives_in_time()
    {
        var (helperOut, appIn) = Pipe(PipeDirection.Out);
        var (helperIn, appOut) = Pipe(PipeDirection.In);
        using var all = new Disposables(helperOut, appIn, helperIn, appOut);
        var ch = new HandoffChannel(appIn, appOut);
        var job = new HandoffJob(HandoffCodec.CurrentVersion, Guid.NewGuid(), HandoffMode.Copy, [@"C:\a\f.txt"], @"C:\b");

        HandoffCodec.WriteJob(helperOut, job);

        Assert.Equal(job.JobId, ch.ReadJob(TimeSpan.FromSeconds(10)).JobId);
    }

    [Fact]
    public void Completed_after_helper_is_gone_does_not_throw()
    {
        var (helperOut, appIn) = Pipe(PipeDirection.Out);
        var (helperIn, appOut) = Pipe(PipeDirection.In);
        using var all = new Disposables(helperOut, appIn, helperIn, appOut);
        var ch = new HandoffChannel(appIn, appOut);

        helperIn.Dispose();

        ch.TrySendCompleted(true);
    }

    [Fact]
    public void Job_and_replies_round_trip()
    {
        var (helperOut, appIn) = Pipe(PipeDirection.Out);
        var (helperIn, appOut) = Pipe(PipeDirection.In);
        using var all = new Disposables(helperOut, appIn, helperIn, appOut);
        var ch = new HandoffChannel(appIn, appOut);
        var job = new HandoffJob(HandoffCodec.CurrentVersion, Guid.NewGuid(), HandoffMode.Move, [@"C:\a\f.txt"], @"C:\b");

        HandoffCodec.WriteJob(helperOut, job);
        Assert.Equal(job.Target, ch.ReadJob(TimeSpan.FromSeconds(10)).Target);

        ch.SendReady();
        Assert.Equal(HandoffReplyKind.Ready, HandoffCodec.ReadReply(helperIn).Kind);

        ch.TrySendCompleted(true);
        var done = HandoffCodec.ReadReply(helperIn);
        Assert.Equal(HandoffReplyKind.Completed, done.Kind);
        Assert.True(done.Complete);
    }

    [Fact]
    public void Refused_reason_is_cut_to_the_protocol_limit()
    {
        var (helperOut, appIn) = Pipe(PipeDirection.Out);
        var (helperIn, appOut) = Pipe(PipeDirection.In);
        using var all = new Disposables(helperOut, appIn, helperIn, appOut);
        var ch = new HandoffChannel(appIn, appOut);

        ch.SendRefused(new string('x', HandoffCodec.MaxReasonChars + 500));

        var reply = HandoffCodec.ReadReply(helperIn);
        Assert.Equal(HandoffReplyKind.Refused, reply.Kind);
        Assert.Equal(HandoffCodec.MaxReasonChars, reply.Reason!.Length);
    }

    [Fact]
    public async Task A_window_closed_after_ready_still_waits_for_go_then_reports_not_complete()
    {
        var (helperOut, appIn) = Pipe(PipeDirection.Out);
        var (helperIn, appOut) = Pipe(PipeDirection.In);
        using var all = new Disposables(helperOut, appIn, helperIn, appOut);
        var ch = new HandoffChannel(appIn, appOut);

        ch.SendReady();
        var waiting = ch.WaitForGoAsync(CancellationToken.None);
        Assert.Equal(HandoffReplyKind.Ready, HandoffCodec.ReadReply(helperIn).Kind);
        Assert.False(waiting.IsCompleted); // the pipe is still open: the helper must not paste

        HandoffCodec.WriteReply(helperOut, new HandoffReply(HandoffReplyKind.Go));
        Assert.True(await waiting);
        ch.TrySendCompleted(false);

        var done = HandoffCodec.ReadReply(helperIn);
        Assert.Equal(HandoffReplyKind.Completed, done.Kind);
        Assert.False(done.Complete);
    }

    private sealed class Disposables(params IDisposable[] items) : IDisposable
    {
        public void Dispose()
        {
            foreach (var i in items)
            {
                i.Dispose();
            }
        }
    }
}
