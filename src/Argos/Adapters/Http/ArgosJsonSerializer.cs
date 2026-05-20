using System.Text.Json;

namespace Argos.Adapters.Http;

/// <summary>
/// Single source of truth for wire-format JSON. The backend expects
/// snake_case / lower-camelCase keys (payload, metadata, env_id, …) —
/// not the PascalCase that <c>System.Text.Json</c> emits by default
/// from anonymous types.
/// </summary>
internal static class ArgosJsonSerializer
{
    public static readonly JsonSerializerOptions Outbound = new()
    {
        PropertyNamingPolicy   = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize(object body) => JsonSerializer.Serialize(body, Outbound);
}
