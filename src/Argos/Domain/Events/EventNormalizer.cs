using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Argos.Exceptions;

namespace Argos.Domain.Events;

/// <summary>
/// Pure transformation that takes a raw event payload + caller-supplied
/// metadata and returns a metadata dictionary with every backend-required
/// key filled in (env_id, client_ip, externalID, …).
/// </summary>
public static class EventNormalizer
{
    public const int SchemaVersion = 2;

    public static Dictionary<string, string> Normalize(
        Dictionary<string, object> payload,
        Dictionary<string, string>? metadata,
        string environmentId)
    {
        var m = metadata != null
            ? new Dictionary<string, string>(metadata)
            : new Dictionary<string, string>();

        if (!m.ContainsKey("env_id") && !string.IsNullOrEmpty(environmentId))
            m["env_id"] = environmentId;

        if (!m.ContainsKey("client_ip"))
            FillClientIp(m, payload);

        if (!m.ContainsKey("externalID") && !m.ContainsKey("external_id"))
            FillUserId(m, payload);

        return m;
    }

    /// <summary>
    /// Converts an ergonomic flat event (event_type/user_id/ip_address) or a
    /// partially-nested event into the strict v2 payload required by the
    /// ingestion parser. Throws <see cref="ArgosValidationException"/> before
    /// any network call when a required field cannot be filled.
    /// </summary>
    public static Dictionary<string, object> NormalizePayload(
        Dictionary<string, object> payload,
        Dictionary<string, string>? metadata)
    {
        if (payload == null)
            throw Invalid("payload", "is required");

        var meta = metadata ?? new Dictionary<string, string>();
        var evt = new Dictionary<string, object>();
        var actor = new Dictionary<string, object>();
        var data = new Dictionary<string, object>();
        var performance = new Dictionary<string, object>();

        var nested = payload.TryGetValue("event", out var eventObj) && AsMap(eventObj) != null;

        if (nested)
        {
            CopyMap(evt, payload["event"]);
            if (payload.TryGetValue("actor", out var actorObj)) CopyMap(actor, actorObj);
            if (payload.TryGetValue("data", out var dataObj)) CopyMap(data, dataObj);
            if (payload.TryGetValue("performance", out var perfObj)) CopyMap(performance, perfObj);
            if (!evt.ContainsKey("timestamp"))
                evt["timestamp"] = FirstNonBlank(Str(payload, "timestamp"), Str(payload, "time")) ?? DateTime.UtcNow.ToString("o");
        }
        else
        {
            if (payload.TryGetValue("actor", out var actorObj)) CopyMap(actor, actorObj);
            if (payload.TryGetValue("data", out var dataObj)) CopyMap(data, dataObj);
            if (payload.TryGetValue("performance", out var perfObj)) CopyMap(performance, perfObj);

            var type = FirstNonBlank(Str(payload, "event_type"), Str(payload, "type"));
            if (type != null) evt["type"] = type;
            evt["method"] = FirstNonBlank(Str(payload, "method"), Str(payload, "http_method")) ?? "POST";
            evt["path"] = FirstNonBlank(Str(payload, "path"), Str(payload, "route"), Str(payload, "url")) ?? "/";
            evt["timestamp"] = FirstNonBlank(Str(payload, "timestamp"), Str(payload, "time")) ?? DateTime.UtcNow.ToString("o");

            Put(actor, "user_id", FirstNonBlank(Str(payload, "user_id"), Str(payload, "userId")));
            Put(actor, "ua", FirstNonBlank(Str(payload, "user_agent"), Str(payload, "userAgent")));
            Put(actor, "session_id", FirstNonBlank(Str(payload, "session_id"), Str(payload, "sessionId")));
            Put(actor, "ip", FirstNonBlank(Str(payload, "client_ip"), Str(payload, "ip_address"), Str(payload, "ip")));

            Put(data, "query", payload.TryGetValue("query", out var q) ? q : null);
            Put(data, "headers", payload.TryGetValue("headers", out var h) ? h : null);
            Put(data, "body", payload.TryGetValue("body", out var b) ? b : null);

            Put(performance, "status_code", payload.TryGetValue("status_code", out var sc) ? sc : null);
            Put(performance, "latency_ms", payload.TryGetValue("latency_ms", out var lm) ? lm : null);
        }

        if (string.IsNullOrWhiteSpace(Str(actor, "ip")))
            Put(actor, "ip", FirstNonBlank(Get(meta, "client_ip"), Get(meta, "ipAddress"), Get(meta, "ip")));
        if (string.IsNullOrWhiteSpace(Str(actor, "user_id")))
            Put(actor, "user_id", FirstNonBlank(Get(meta, "externalID"), Get(meta, "external_id")));
        if (string.IsNullOrWhiteSpace(Str(actor, "ua")))
            Put(actor, "ua", FirstNonBlank(Get(meta, "userAgent"), Get(meta, "user_agent")));
        if (string.IsNullOrWhiteSpace(Str(actor, "session_id")))
            Put(actor, "session_id", FirstNonBlank(Get(meta, "sessionID"), Get(meta, "session_id")));

        if (data.TryGetValue("query", out var queryValue) && queryValue is string queryString)
            data["query"] = ParseQuery(queryString);
        data["query"] = data.TryGetValue("query", out var qm) && AsMap(qm) is { } queryMap
            ? queryMap
            : new Dictionary<string, object>();
        data["headers"] = data.TryGetValue("headers", out var hm) && AsMap(hm) is { } headerMap
            ? headerMap
            : new Dictionary<string, object>();
        if (data.TryGetValue("body", out var body) && body != null && !data.ContainsKey("body_encoding"))
            data["body_encoding"] = "json";

        var normalized = new Dictionary<string, object>
        {
            ["schema_version"] = SchemaVersion,
            ["event"] = evt,
            ["actor"] = actor,
            ["data"] = data,
        };
        if (performance.Count > 0) normalized["performance"] = performance;

        Validate(normalized);
        return normalized;
    }

    /// <summary>Enforces the four fields the real ingestion parser requires.</summary>
    public static void Validate(Dictionary<string, object> payload)
    {
        var evt = AsMap(Get(payload, "event")) ?? new Dictionary<string, object>();
        var actor = AsMap(Get(payload, "actor")) ?? new Dictionary<string, object>();

        Require(evt, "event.type", "type");
        Require(evt, "event.method", "method");
        Require(evt, "event.path", "path");
        Require(actor, "actor.ip", "ip");

        if (!(Get(payload, "schema_version") is int version) || version != SchemaVersion)
            throw Invalid("schema_version", $"must be {SchemaVersion}");
    }

    private static void Require(Dictionary<string, object> map, string field, string key)
    {
        if (string.IsNullOrWhiteSpace(Str(map, key)))
            throw Invalid(field, "is required");
    }

    private static ArgosValidationException Invalid(string field, string message) =>
        new($"Invalid v2 event: {field} {message}");

    private static void FillClientIp(Dictionary<string, string> m, Dictionary<string, object> payload)
    {
        if (m.TryGetValue("ipAddress", out var ipAddr))
        {
            m["client_ip"] = ipAddr;
            return;
        }
        if (payload.TryGetValue("ip_address", out var pIp) && pIp is string pIpStr)
        {
            m["client_ip"] = pIpStr;
            return;
        }
        var actor = payload.TryGetValue("actor", out var pActor) ? AsMap(pActor) : null;
        if (actor != null && actor.TryGetValue("ip", out var aIp) && aIp is string aIpStr)
            m["client_ip"] = aIpStr;
    }

    private static void FillUserId(Dictionary<string, string> m, Dictionary<string, object> payload)
    {
        var userId = "anonymous";
        if (payload.TryGetValue("user_id", out var pUid) && pUid is string pUidStr)
            userId = pUidStr;
        else
        {
            var actor = payload.TryGetValue("actor", out var pActor) ? AsMap(pActor) : null;
            if (actor != null && actor.TryGetValue("user_id", out var aUid) && aUid is string aUidStr)
                userId = aUidStr;
        }
        m["externalID"] = userId;
    }

    private static Dictionary<string, object>? AsMap(object? value)
    {
        if (value is Dictionary<string, object> dict) return dict;
        if (value is IDictionary<string, object> other) return new Dictionary<string, object>(other);
        if (value is IDictionary<string, string> strings)
        {
            var converted = new Dictionary<string, object>();
            foreach (var kv in strings) converted[kv.Key] = kv.Value;
            return converted;
        }
        if (value is JsonElement el && el.ValueKind == JsonValueKind.Object)
        {
            var result = new Dictionary<string, object>();
            foreach (var p in el.EnumerateObject())
                result[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : p.Value.Clone();
            return result;
        }
        return null;
    }

    private static void CopyMap(Dictionary<string, object> target, object? source)
    {
        var map = AsMap(source);
        if (map == null) return;
        foreach (var kv in map) target[kv.Key] = kv.Value;
    }

    private static object? Get(Dictionary<string, object> map, string key) =>
        map.TryGetValue(key, out var value) ? value : null;

    private static string? Get(Dictionary<string, string> map, string key) =>
        map.TryGetValue(key, out var value) ? value : null;

    private static string? Str(Dictionary<string, object> map, string key) => Str(Get(map, key));

    private static string? Str(object? value)
    {
        switch (value)
        {
            case null: return null;
            case string s: return s;
            case JsonElement el when el.ValueKind == JsonValueKind.String: return el.GetString();
            case JsonElement el when el.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False:
                return el.ToString();
            case bool b: return b ? "true" : "false";
            case IFormattable f: return f.ToString(null, CultureInfo.InvariantCulture);
            default: return null;
        }
    }

    private static string? FirstNonBlank(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static void Put(Dictionary<string, object> map, string key, object? value)
    {
        if (value != null) map[key] = value;
    }

    private static Dictionary<string, object> ParseQuery(string raw)
    {
        var query = new Dictionary<string, object>();
        if (string.IsNullOrWhiteSpace(raw)) return query;
        foreach (var pair in raw.Split('&'))
        {
            if (pair.Length == 0) continue;
            var idx = pair.IndexOf('=');
            var key = idx < 0 ? pair : pair.Substring(0, idx);
            var value = idx < 0 ? string.Empty : pair.Substring(idx + 1);
            query[Uri.UnescapeDataString(key)] = Uri.UnescapeDataString(value);
        }
        return query;
    }
}
