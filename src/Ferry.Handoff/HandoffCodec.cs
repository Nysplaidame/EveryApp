using System.Buffers.Binary;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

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
    public const int MaxReasonChars = 1_024;

    /// <summary>
    /// Replies are tiny: a kind, a flag and at most <see cref="MaxReasonChars"/> of reason. Even escaped at six bytes a
    /// char (about 6 KiB) the longest one fits, so a reply frame larger than this is refused before it is read.
    /// </summary>
    public const int MaxReplyFrameBytes = 8 * 1024;

    // Relaxed escaping keeps non-ASCII paths compact so a full-size job fits in one frame.
    private static readonly HandoffJsonContext Context = new(new JsonSerializerOptions
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    });

    public static void WriteJob(Stream s, HandoffJob job)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(job);
        ValidateJob(job);
        WriteFrame(s, JsonSerializer.SerializeToUtf8Bytes(job, Context.HandoffJob), MaxFrameBytes);
    }

    public static HandoffJob ReadJob(Stream s)
    {
        ArgumentNullException.ThrowIfNull(s);
        byte[] body = ReadFrame(s, MaxFrameBytes);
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
        WriteFrame(s, JsonSerializer.SerializeToUtf8Bytes(reply, Context.HandoffReply), MaxReplyFrameBytes);
    }

    public static HandoffReply ReadReply(Stream s)
    {
        ArgumentNullException.ThrowIfNull(s);
        byte[] body = ReadFrame(s, MaxReplyFrameBytes);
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

        if (!IsWellFormed(job.Target))
        {
            throw new HandoffException("The job target path is not valid text.");
        }

        foreach (string source in job.Sources)
        {
            if (!IsWellFormed(source))
            {
                throw new HandoffException("A job source path is not valid text.");
            }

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

        if (reply.Complete && reply.Kind != HandoffReplyKind.Completed)
        {
            throw new HandoffException("Only a completed reply can be marked complete.");
        }

        if (reply.Reason is { Length: > MaxReasonChars })
        {
            throw new HandoffException("The reply reason is too long.");
        }
    }

    // An unpaired surrogate would be silently turned into U+FFFD by UTF-8, pointing at a different path.
    private static bool IsWellFormed(string? text)
    {
        if (text is null)
        {
            return true;
        }

        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(text[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static void WriteFrame(Stream s, byte[] body, int maxBytes)
    {
        if (body.Length == 0 || body.Length > maxBytes)
        {
            throw new HandoffException("The message is too large to send.");
        }

        Span<byte> prefix = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(prefix, body.Length);
        s.Write(prefix);
        s.Write(body);
        s.Flush();
    }

    private static byte[] ReadFrame(Stream s, int maxBytes)
    {
        Span<byte> prefix = stackalloc byte[sizeof(int)];
        s.ReadExactly(prefix);
        int length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length <= 0 || length > maxBytes)
        {
            throw new HandoffException("The message length is not valid.");
        }

        byte[] body = new byte[length];
        s.ReadExactly(body);
        return body;
    }
}
