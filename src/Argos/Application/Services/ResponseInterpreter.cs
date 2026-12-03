using System.Text.Json;
using Argos.Exceptions;
using Argos.Models;
using Argos.Ports.Outbound;

namespace Argos.Application;

/// <summary>
/// Translates raw <see cref="TransportResponse"/> into typed results
/// or throws the right <see cref="ArgosException"/> subtype.
/// Centralizes wire-format quirks (verdict-bearing 403s, missing fields,
/// case-insensitive verdict keys, …) in one place.
/// </summary>
internal static class ResponseInterpreter
{
    private static readonly JsonSerializerOptions ReadOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static T Interpret<T>(TransportResponse res)
    {
        if (res.IsSuccess) return Deserialize<T>(res.Body);

        if (res.StatusCode == 401)
            throw new ArgosAuthenticationException("Invalid API key", res.StatusCode, res.Body);

        if (res.StatusCode == 403)
            return Interpret403<T>(res);

        if (res.StatusCode == 429)
            throw new ArgosRateLimitException(
                "Rate limit exceeded",
                res.StatusCode,
                res.Body,
                res.RetryAfterSeconds ?? 60.0);

        if (res.StatusCode >= 500)
            throw new ArgosException($"Server error: {res.StatusCode}", res.StatusCode, res.Body);

        throw new ArgosException($"API error: {res.StatusCode}", res.StatusCode, res.Body);
    }

    private static T Interpret403<T>(TransportResponse res)
    {
        // A 403 on /api/v1/ingest = ML engine's BLOCK verdict. Surface it as
        // an Event so the middleware behaves exactly like the success path.
        if (typeof(T) == typeof(Event))
        {
            Event? evt = null;
            try { evt = JsonSerializer.Deserialize<Event>(res.Body, ReadOpts); }
            catch { /* fall through */ }

            evt ??= new Event();
            evt.EventId ??= evt.Id;
            evt.Id ??= evt.EventId;
            if (string.IsNullOrEmpty(evt.Signal)) evt.Signal = Verdict.Block;
            evt.Decision ??= new Decision
            {
                Verdict = Verdict.Block,
                Reason = evt.Reason ?? "Blocked by Argos security policy",
            };
            return (T)(object)evt;
        }

        if (typeof(T) == typeof(JsonElement))
        {
            try
            {
                using var doc = JsonDocument.Parse(res.Body);
                return (T)(object)doc.RootElement.Clone();
            }
            catch { /* fall through */ }
        }

        throw new ArgosAuthenticationException("Access denied", res.StatusCode, res.Body);
    }

    private static T Deserialize<T>(string body)
    {
        if (typeof(T) == typeof(JsonElement))
        {
            if (string.IsNullOrWhiteSpace(body)) return default!;
            using var doc = JsonDocument.Parse(body);
            return (T)(object)doc.RootElement.Clone();
        }
        var result = JsonSerializer.Deserialize<T>(body, ReadOpts)
            ?? throw new ArgosException("Failed to deserialize response");
        if (result is Event evt)
        {
            evt.Id ??= evt.EventId;
            evt.EventId ??= evt.Id;
            var verdict = evt.GetVerdict();
            if (evt.Decision == null && (!string.IsNullOrEmpty(verdict) || !string.IsNullOrEmpty(evt.Reason)))
                evt.Decision = new Decision { Verdict = verdict, Reason = evt.Reason };
        }
        return result;
    }
}
