using System.IO;
using Ferry.Handoff;

namespace Ferry.App.Intake;

/// <summary>The two inherited pipes to the helper: jobs and go-ahead in, replies out.</summary>
public sealed class HandoffChannel(Stream fromHelper, Stream toHelper) : IDisposable
{
    public HandoffJob ReadJob() => HandoffCodec.ReadJob(fromHelper);

    public void SendReady() => Send(new HandoffReply(HandoffReplyKind.Ready));

    public void SendRefused(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        string cut = reason.Length > HandoffCodec.MaxReasonChars ? reason[..HandoffCodec.MaxReasonChars] : reason;
        Send(new HandoffReply(HandoffReplyKind.Refused, cut));
    }

    /// <summary>True only when the helper says go. False when the pipe closes, breaks or carries something else.</summary>
    public async Task<bool> WaitForGoAsync(CancellationToken ct)
    {
        try
        {
            HandoffReply reply = await Task.Run(() => HandoffCodec.ReadReply(fromHelper), CancellationToken.None).WaitAsync(ct).ConfigureAwait(false);
            return reply.Kind == HandoffReplyKind.Go;
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException or HandoffException or ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>Tells the helper the job ended. A helper that is already gone is not an error.</summary>
    public void TrySendCompleted(bool complete)
    {
        try
        {
            Send(new HandoffReply(HandoffReplyKind.Completed, Complete: complete));
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        fromHelper.Dispose();
        toHelper.Dispose();
    }

    private void Send(HandoffReply reply)
    {
        HandoffCodec.WriteReply(toHelper, reply);
        toHelper.Flush();
    }
}
