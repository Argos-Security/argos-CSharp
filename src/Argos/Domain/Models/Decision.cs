using System.Text.Json.Serialization;

namespace Argos.Models;

public class Decision
{
    [JsonPropertyName("verdict")]
    public string? Verdict { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }
}
