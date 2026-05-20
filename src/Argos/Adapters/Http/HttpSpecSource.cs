using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Argos.Ports.Outbound;

namespace Argos.Adapters.Http;

/// <summary>
/// Default <see cref="ISpecSource"/> — fetches the OpenAPI document
/// from <c>GET /api/v1/spec</c> via the configured transport.
/// </summary>
public sealed class HttpSpecSource : ISpecSource
{
    private readonly IArgosTransport _transport;

    public HttpSpecSource(IArgosTransport transport) => _transport = transport;

    public async Task<string?> FetchAsync(CancellationToken ct = default)
    {
        var res = await _transport.SendAsync(new TransportRequest(HttpMethod.Get, "/api/v1/spec"), ct);
        if (!res.IsSuccess) return null;

        using var envelope = JsonDocument.Parse(res.Body);
        if (!envelope.RootElement.TryGetProperty("spec", out var specEl)) return null;

        if (specEl.ValueKind == JsonValueKind.String) return specEl.GetString();
        return specEl.GetRawText();
    }
}
