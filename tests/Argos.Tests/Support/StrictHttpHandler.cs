using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Argos.Tests.Support;

/// <summary>
/// Strict stand-in for the real ingestion service. Parses the outgoing request
/// and enforces the same required v2 fields and headers as
/// services/ingestion/internal/domain/event.go. Returns 400 for invalid input
/// and 403 + { verdict: "BLOCK" } for a blocked event.
/// </summary>
public sealed class StrictHttpHandler : HttpMessageHandler
{
    public bool Block { get; set; }
    public int RequestCount { get; private set; }
    public string? LastApiKey { get; private set; }
    public string? LastEnvironmentId { get; private set; }
    public string? LastAuthorization { get; private set; }
    public string? LastBody { get; private set; }
    public JsonElement? LastPayload { get; private set; }
    public List<JsonElement> LastBatch { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        RequestCount++;
        LastApiKey = Header(request, "X-API-Key");
        LastEnvironmentId = Header(request, "X-Environment-ID");
        LastAuthorization = Header(request, "Authorization");

        var body = request.Content == null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken);
        LastBody = body;

        if (string.IsNullOrEmpty(LastApiKey))
            return Json(HttpStatusCode.Unauthorized, "{\"error\":\"X-API-Key is required\"}");
        if (string.IsNullOrEmpty(LastEnvironmentId))
            return Json(HttpStatusCode.BadRequest, "{\"error\":\"X-Environment-ID is required\"}");

        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        if (path.EndsWith("/batch", StringComparison.Ordinal))
        {
            var packet = JsonDocument.Parse(body);
            if (!packet.RootElement.TryGetProperty("events", out var events) ||
                events.ValueKind != JsonValueKind.Array)
                return Json(HttpStatusCode.BadRequest, "{\"error\":\"events is required\"}");

            LastBatch.Clear();
            foreach (var item in events.EnumerateArray())
            {
                if (!item.TryGetProperty("payload", out var batchPayload))
                    return Json(HttpStatusCode.BadRequest, "{\"error\":\"payload is required\"}");
                var failure = Validate(batchPayload);
                if (failure != null)
                    return Json(HttpStatusCode.BadRequest, $"{{\"error\":\"{failure}\"}}");
                LastBatch.Add(batchPayload.Clone());
            }

            var ids = string.Join(",", System.Linq.Enumerable.Range(0, LastBatch.Count)
                .Select(i => $"\"batch_{i}\""));
            return Json(HttpStatusCode.OK, $"{{\"event_ids\":[{ids}],\"verdict\":\"ALLOW\"}}");
        }

        var root = JsonDocument.Parse(body);
        if (!root.RootElement.TryGetProperty("payload", out var payload))
            return Json(HttpStatusCode.BadRequest, "{\"error\":\"payload is required\"}");

        var error = Validate(payload);
        if (error != null)
            return Json(HttpStatusCode.BadRequest, $"{{\"error\":\"{error}\"}}");

        LastPayload = payload.Clone();
        if (Block)
            return Json(HttpStatusCode.Forbidden,
                "{\"verdict\":\"BLOCK\",\"anomaly_score\":0.93,\"event_id\":\"evt_block\",\"reason\":\"blocked by policy\"}");

        return Json(HttpStatusCode.OK,
            "{\"verdict\":\"ALLOW\",\"anomaly_score\":0.01,\"event_id\":\"evt_ok\",\"reason\":\"ok\"}");
    }

    public static string? Validate(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object) return "payload must be an object";
        if (!payload.TryGetProperty("schema_version", out var schema) ||
            schema.ValueKind != JsonValueKind.Number || schema.GetInt32() != 2)
            return "schema_version must be 2";
        if (!payload.TryGetProperty("event", out var evt) || evt.ValueKind != JsonValueKind.Object)
            return "event is required";
        if (!payload.TryGetProperty("actor", out var actor) || actor.ValueKind != JsonValueKind.Object)
            return "actor is required";

        foreach (var field in new[] { "type", "method", "path" })
        {
            if (!evt.TryGetProperty(field, out var value) ||
                value.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(value.GetString()))
                return $"event.{field} is required";
        }

        if (!actor.TryGetProperty("ip", out var ip) ||
            ip.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(ip.GetString()))
            return "actor.ip is required";

        return null;
    }

    internal static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

    private static string? Header(HttpRequestMessage request, string name) =>
        request.Headers.TryGetValues(name, out var values)
            ? System.Linq.Enumerable.FirstOrDefault(values)
            : null;
}

/// <summary>Returns a scripted sequence of status codes (last one repeats).</summary>
public sealed class SequenceHandler : HttpMessageHandler
{
    private readonly Queue<int> _statuses;
    private readonly int _last;
    public int RequestCount { get; private set; }

    public SequenceHandler(params int[] statuses)
    {
        _statuses = new Queue<int>(statuses);
        _last = statuses.Length == 0 ? 200 : statuses[^1];
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        RequestCount++;
        var status = _statuses.Count > 0 ? _statuses.Dequeue() : _last;
        var body = status is >= 200 and < 300
            ? "{\"verdict\":\"ALLOW\",\"event_id\":\"evt_ok\",\"reason\":\"ok\"}"
            : "{\"error\":\"simulated\"}";
        return Task.FromResult(StrictHttpHandler.Json((HttpStatusCode)status, body));
    }
}
