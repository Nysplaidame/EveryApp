using System.Text.Json.Serialization;

namespace Ferry.Handoff;

/// <summary>Source-generated JSON metadata: no reflection, so it is safe under Native AOT and trimming.</summary>
[JsonSourceGenerationOptions(
    UseStringEnumConverter = true,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(HandoffJob))]
[JsonSerializable(typeof(HandoffReply))]
internal sealed partial class HandoffJsonContext : JsonSerializerContext
{
}
