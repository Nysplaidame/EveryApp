using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ferry.Handoff;

/// <summary>What the copy window does with the sources.</summary>
[JsonConverter(typeof(StrictModeConverter))]
public enum HandoffMode
{
    Copy,
    Move,
}

/// <summary>The paste job the tray helper sends to the copy window.</summary>
public sealed record HandoffJob(int Version, Guid JobId, HandoffMode Mode, IReadOnlyList<string> Sources, string Target);

/// <summary>What the copy window answers.</summary>
[JsonConverter(typeof(StrictReplyKindConverter))]
public enum HandoffReplyKind
{
    Ready,
    Refused,
    Go,
    Completed,
}

/// <summary>A reply from the copy window. <paramref name="Complete"/> means every item finished with no problems; it is only meaningful on <see cref="HandoffReplyKind.Completed"/>.</summary>
public sealed record HandoffReply(HandoffReplyKind Kind, string? Reason = null, bool Complete = false);

/// <summary>Accepts only the exact member names: no integers, no other casing, no combinations.</summary>
internal sealed class StrictModeConverter : JsonConverter<HandoffMode>
{
    public override HandoffMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String
            ? reader.GetString() switch
            {
                nameof(HandoffMode.Copy) => HandoffMode.Copy,
                nameof(HandoffMode.Move) => HandoffMode.Move,
                _ => throw new JsonException("Unknown mode."),
            }
            : throw new JsonException("The mode must be a string.");

    public override void Write(Utf8JsonWriter writer, HandoffMode value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            HandoffMode.Copy => nameof(HandoffMode.Copy),
            HandoffMode.Move => nameof(HandoffMode.Move),
            _ => throw new JsonException("Unknown mode."),
        });
}

/// <summary>Accepts only the exact member names: no integers, no other casing, no combinations.</summary>
internal sealed class StrictReplyKindConverter : JsonConverter<HandoffReplyKind>
{
    public override HandoffReplyKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String
            ? reader.GetString() switch
            {
                nameof(HandoffReplyKind.Ready) => HandoffReplyKind.Ready,
                nameof(HandoffReplyKind.Refused) => HandoffReplyKind.Refused,
                nameof(HandoffReplyKind.Go) => HandoffReplyKind.Go,
                nameof(HandoffReplyKind.Completed) => HandoffReplyKind.Completed,
                _ => throw new JsonException("Unknown reply kind."),
            }
            : throw new JsonException("The reply kind must be a string.");

    public override void Write(Utf8JsonWriter writer, HandoffReplyKind value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            HandoffReplyKind.Ready => nameof(HandoffReplyKind.Ready),
            HandoffReplyKind.Refused => nameof(HandoffReplyKind.Refused),
            HandoffReplyKind.Go => nameof(HandoffReplyKind.Go),
            HandoffReplyKind.Completed => nameof(HandoffReplyKind.Completed),
            _ => throw new JsonException("Unknown reply kind."),
        });
}
