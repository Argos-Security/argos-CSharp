using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Argos.Ports.Outbound;

namespace Argos.Application.UseCases;

/// <summary>
/// Best-effort: ask the gateway who we are (env_id, org_id) using
/// only the API key. Failure is silent — the SDK continues without
/// a populated environment_id (the backend will derive it from the
/// API key during ingest anyway).
/// </summary>
public class DetectEnvironmentUseCase
{
    private readonly IArgosTransport _transport;
    private readonly ArgosConfig     _config;

    public DetectEnvironmentUseCase(IArgosTransport transport, ArgosConfig config)
    {
        _transport = transport;
        _config    = config;
    }

    public async Task ExecuteAsync()
    {
        if (!string.IsNullOrEmpty(_config.EnvironmentId)) return;
        try
        {
            var res = await _transport.SendAsync(new TransportRequest(HttpMethod.Get, "/api/v1/me"));
            if (!res.IsSuccess) return;
            using var doc = JsonDocument.Parse(res.Body);
            if (doc.RootElement.TryGetProperty("environment_id", out var envId))
                _config.EnvironmentId = envId.GetString() ?? string.Empty;
        }
        catch { /* best effort */ }
    }
}
