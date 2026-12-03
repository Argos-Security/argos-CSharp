using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Argos.Models;

public class Event
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("event_id")]
    public string? EventId { get; set; }

    [JsonPropertyName("session_id")]
    public string? SessionId { get; set; }

    [JsonPropertyName("environment_id")]
    public string? EnvironmentId { get; set; }

    [JsonPropertyName("time")]
    public string? Time { get; set; }

    [JsonPropertyName("signal")]
    public string? Signal { get; set; }

    [JsonPropertyName("verdict")]
    public string? Verdict { get; set; }

    [JsonPropertyName("payload")]
    public Dictionary<string, object>? Payload { get; set; }

    [JsonPropertyName("decision")]
    public Decision? Decision { get; set; }

    [JsonPropertyName("anomaly_score")]
    public double? AnomalyScore { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    /// <summary>
    /// Returns the normalized BLOCK/ALLOW verdict, checking every field
    /// the backend might populate (signal → verdict → decision.verdict).
    /// </summary>
    public string GetVerdict()
    {
        var raw = Signal ?? Verdict ?? Decision?.Verdict ?? string.Empty;
        return string.IsNullOrEmpty(raw) ? string.Empty : raw.ToUpperInvariant();
    }
}
