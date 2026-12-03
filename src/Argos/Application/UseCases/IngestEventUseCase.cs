using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Argos.Domain.Caching;
using Argos.Domain.Events;
using Argos.Exceptions;
using Argos.Models;
using Argos.Ports.Outbound;
using Argos.Validation;

namespace Argos.Application.UseCases;

/// <summary>
/// Single responsibility: ingest one event. Composes metadata
/// normalization → metadata validation → spec validation → transport →
/// optional auto-block.
/// </summary>
public class IngestEventUseCase
{
    private static readonly JsonSerializerOptions SnakeCase = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly ArgosConfig _config;
    private readonly IArgosTransport _transport;
    private readonly SpecValidationService _spec;
    private readonly BlocklistCache _cache;
    private readonly BlockEntityUseCase _block;
    private readonly IDiagnostics _diag;

    public IngestEventUseCase(
        ArgosConfig config,
        IArgosTransport transport,
        SpecValidationService spec,
        BlocklistCache cache,
        BlockEntityUseCase block,
        IDiagnostics diag)
    {
        _config = config;
        _transport = transport;
        _spec = spec;
        _cache = cache;
        _block = block;
        _diag = diag;
    }

    public async Task<Event> ExecuteAsync(
        Dictionary<string, object> payload,
        Dictionary<string, string>? metadata)
    {
        var payloadV2 = EventNormalizer.NormalizePayload(payload, metadata);
        var meta = EventNormalizer.Normalize(payloadV2, metadata, _config.EnvironmentId);
        MetadataValidator.Validate(meta);
        await AttachSpecValidationAsync(payloadV2, meta);

        var res = await _transport.SendAsync(new TransportRequest(
            HttpMethod.Post,
            "/api/v1/ingest",
            new { payload = payloadV2, metadata = meta }));

        var evt = ResponseInterpreter.Interpret<Event>(res);
        evt.Payload = payloadV2;

        if (_config.AutoBlockOnBlock && Verdict.IsBlock(evt.GetVerdict()))
            QueueAutoBlock(meta);

        return evt;
    }

    private async Task AttachSpecValidationAsync(
        Dictionary<string, object> payload,
        Dictionary<string, string> meta)
    {
        try
        {
            if (!TryExtractRequest(payload, out var method, out var path, out var headers, out var query, out var body))
                return;

            var result = await _spec.ValidateAsync(method, path, headers, query, body);
            if (result != null)
                meta["sdk_validation"] = JsonSerializer.Serialize(result, SnakeCase);
        }
        catch (Exception e)
        {
            _diag.Warn($"[Argos-SDK] Event local validation error: {e.Message}");
        }
    }

    private static bool TryExtractRequest(
        Dictionary<string, object> payload,
        out string method,
        out string path,
        out IDictionary<string, string>? headers,
        out IDictionary<string, string>? query,
        out string? body)
    {
        method = ""; path = "";
        headers = null; query = null; body = null;

        if (!payload.TryGetValue("event", out var eventObj) || eventObj is not Dictionary<string, object> evt) return false;
        if (!evt.TryGetValue("method", out var methodObj) || methodObj is not string m) return false;
        if (!evt.TryGetValue("path", out var pathObj) || pathObj is not string p) return false;

        method = m; path = p;

        if (payload.TryGetValue("data", out var dataObj) && dataObj is Dictionary<string, object> data)
        {
            if (data.TryGetValue("headers", out var hObj)) headers = ToStringDictionary(hObj);
            if (data.TryGetValue("query", out var qObj)) query = ToStringDictionary(qObj);
            if (data.TryGetValue("body", out var bObj) && bObj is string b) body = b;
        }
        return true;
    }

    private static IDictionary<string, string>? ToStringDictionary(object? value)
    {
        if (value is Dictionary<string, string> strings) return strings;
        if (value is IDictionary<string, object> objects)
        {
            var converted = new Dictionary<string, string>();
            foreach (var kv in objects) converted[kv.Key] = kv.Value?.ToString() ?? string.Empty;
            return converted;
        }
        return null;
    }

    private void QueueAutoBlock(Dictionary<string, string> meta)
    {
        if (!meta.TryGetValue("client_ip", out var ip)) return;
        if (!meta.TryGetValue("env_id", out var env)) return;

        // Update cache eagerly so the next request is blocked before the
        // async API call returns.
        _cache.Set($"ip:{ip}", true, "Auto-blocked: BLOCK verdict");

        _ = _block.BlockIpAsync(ip, env, "Auto-blocked: BLOCK verdict")
            .ContinueWith(t =>
            {
                if (t.IsFaulted)
                    _diag.Error($"[Argos] Auto-block failed for IP {ip}: {t.Exception?.Message}");
            });
    }
}
