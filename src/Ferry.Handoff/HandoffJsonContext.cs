using System.Text.Json.Serialization;

namespace Ferry.Handoff;

/// <summary>Source-generated JSON metadata: no reflection, so it is safe under Native AOT and trimming.</summary>
[JsonSourceGenerationOptions(
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true,
    AllowDuplicateProperties = false,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(HandoffJob))]
[JsonSerializable(typeof(HandoffReply))]
internal sealed partial class HandoffJsonContext : JsonSerializerContext
{
}
