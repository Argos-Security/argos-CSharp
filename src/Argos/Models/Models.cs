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

    [JsonPropertyName("payload")]
    public Dictionary<string, object>? Payload { get; set; }

    [JsonPropertyName("decision")]
    public Decision? Decision { get; set; }

    [JsonPropertyName("anomaly_score")]
    public double? AnomalyScore { get; set; }

    public string GetVerdict()
    {
        if (!string.IsNullOrEmpty(Signal))
        {
            return Signal;
        }
        if (Decision != null && !string.IsNullOrEmpty(Decision.Verdict))
        {
            return Decision.Verdict;
        }
        return string.Empty;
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
