using System.Buffers.Binary;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Ferry.Handoff;

/// <summary>A hand-off message was malformed, oversized or invalid.</summary>
public sealed class HandoffException(string message) : Exception(message);

/// <summary>
/// Frames messages as a 4-byte little-endian length followed by UTF-8 JSON. Everything read is untrusted:
/// the length is checked before any body is allocated, and every failure is a <see cref="HandoffException"/>
/// (or <see cref="EndOfStreamException"/> when the stream ends early). Checks here are counts and lengths only;
/// path meaning is the receiver's job.
/// </summary>
public static class HandoffCodec
{
    public const int CurrentVersion = 1;
    public const int MaxFrameBytes = 16 * 1024 * 1024;
    public const int MaxSources = 200_000;
    public const int MaxPathChars = 32_767;

    // Relaxed escaping keeps non-ASCII paths compact so a full-size job fits in one frame.
    private static readonly HandoffJsonContext Context = new(new JsonSerializerOptions
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    public static void WriteJob(Stream s, HandoffJob job)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(job);
        ValidateJob(job);
        WriteFrame(s, JsonSerializer.SerializeToUtf8Bytes(job, Context.HandoffJob));
    }

    public static HandoffJob ReadJob(Stream s)
    {
        ArgumentNullException.ThrowIfNull(s);
        byte[] body = ReadFrame(s);
        HandoffJob? job;
        try
        {
            job = JsonSerializer.Deserialize(body, Context.HandoffJob);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            throw new HandoffException("The job message is not valid.");
        }

        if (job is null)
        {
            throw new HandoffException("The job message is empty.");
        }

        ValidateJob(job);
        return job;
    }

    public static void WriteReply(Stream s, HandoffReply reply)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(reply);
        ValidateReply(reply);
        WriteFrame(s, JsonSerializer.SerializeToUtf8Bytes(reply, Context.HandoffReply));
    }

    public static HandoffReply ReadReply(Stream s)
    {
        ArgumentNullException.ThrowIfNull(s);
        byte[] body = ReadFrame(s);
        HandoffReply? reply;
        try
        {
            reply = JsonSerializer.Deserialize(body, Context.HandoffReply);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            throw new HandoffException("The reply message is not valid.");
        }

        if (reply is null)
        {
            throw new HandoffException("The reply message is empty.");
        }

        ValidateReply(reply);
        return reply;
    }

    private static void ValidateJob(HandoffJob job)
    {
        if (job.Version != CurrentVersion)
        {
            throw new HandoffException("The job message version is not supported.");
        }

        if (!Enum.IsDefined(job.Mode))
        {
            throw new HandoffException("The job mode is not known.");
        }

        if (job.Sources is null || job.Sources.Count == 0)
        {
            throw new HandoffException("The job has no sources.");
        }

        if (job.Sources.Count > MaxSources)
        {
            throw new HandoffException("The job has too many sources.");
        }

        if (string.IsNullOrEmpty(job.Target))
        {
            throw new HandoffException("The job has no target.");
        }

        if (job.Target.Length > MaxPathChars)
        {
            throw new HandoffException("The job target path is too long.");
        }

        foreach (string source in job.Sources)
        {
            if (string.IsNullOrEmpty(source))
            {
                throw new HandoffException("The job has an empty source.");
            }

            if (source.Length > MaxPathChars)
            {
                throw new HandoffException("A job source path is too long.");
            }
        }
    }

    private static void ValidateReply(HandoffReply reply)
    {
        if (!Enum.IsDefined(reply.Kind))
        {
            throw new HandoffException("The reply kind is not known.");
        }
    }

    private static void WriteFrame(Stream s, byte[] body)
    {
        if (body.Length == 0 || body.Length > MaxFrameBytes)
        {
            throw new HandoffException("The message is too large to send.");
        }

        Span<byte> prefix = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(prefix, body.Length);
        s.Write(prefix);
        s.Write(body);
        s.Flush();
    }

    private static byte[] ReadFrame(Stream s)
    {
        Span<byte> prefix = stackalloc byte[sizeof(int)];
        s.ReadExactly(prefix);
        int length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length <= 0 || length > MaxFrameBytes)
        {
            throw new HandoffException("The message length is not valid.");
        }

        byte[] body = new byte[length];
        s.ReadExactly(body);
        return body;
    }
}
