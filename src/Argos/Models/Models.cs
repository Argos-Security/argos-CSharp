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

    // The API may return the verdict in any of these fields
    [JsonPropertyName("signal")]
    public string? Signal { get; set; }

    [JsonPropertyName("verdict")]
    public string? Verdict { get; set; }

    [JsonPropertyName("Verdict")]
    public string? VerdictCapital { get; set; }

    [JsonPropertyName("payload")]
    public Dictionary<string, object>? Payload { get; set; }

    [JsonPropertyName("decision")]
    public Decision? Decision { get; set; }

    [JsonPropertyName("anomaly_score")]
    public double? AnomalyScore { get; set; }

    /// <summary>
    /// Returns the normalized BLOCK/ALLOW verdict from the API response.
    /// Checks all possible field names: signal, verdict, Verdict, decision.verdict
    /// Matches Python's normalize_event_response logic.
    /// </summary>
    public string GetVerdict()
    {
        // Check all possible fields — same order as Python's normalize_event_response
        var raw = Signal ?? Verdict ?? VerdictCapital ?? Decision?.Verdict ?? string.Empty;
        return string.IsNullOrEmpty(raw) ? string.Empty : raw.ToUpperInvariant();
    }
}

public class Decision
{
    [JsonPropertyName("verdict")]
    public string? Verdict { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }
}

public class BlocklistEntry
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("value")]
    public string? Value { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    [JsonPropertyName("blocked_at")]
    public string? BlockedAt { get; set; }

    [JsonPropertyName("expires_at")]
    public string? ExpiresAt { get; set; }

    [JsonPropertyName("environment_id")]
    public string? EnvironmentId { get; set; }
    
    public bool IsIp() => Type == "ip";
    public bool IsUser() => Type == "user";
}

public class BlockStatus
{
    public bool IpBlocked { get; set; }
    public string? IpReason { get; set; }
    public bool UserBlocked { get; set; }
    public string? UserReason { get; set; }
    public bool Blocked { get; set; }
    public string? BlockReason { get; set; }
}
