using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using Argos.Models;
using Argos.Ports.Outbound;

namespace Argos.Application.UseCases;

public class BlockEntityUseCase
{
    private readonly IArgosTransport _transport;

    public BlockEntityUseCase(IArgosTransport transport) => _transport = transport;

    public async Task<BlocklistEntry> BlockIpAsync(string ip, string environmentId, string? reason = null)
    {
        var res = await _transport.SendAsync(new TransportRequest(
            HttpMethod.Post,
            "/api/v1/admin/blocklist",
            new { type = "ip", value = ip, environment_id = environmentId, reason }));
        return ResponseInterpreter.Interpret<BlocklistEntry>(res);
    }

    public async Task<BlocklistEntry> BlockUserAsync(string userId, string environmentId, string? reason = null)
    {
        var res = await _transport.SendAsync(new TransportRequest(
            HttpMethod.Post,
            "/api/v1/admin/blocklist",
            new { type = "user", value = userId, environment_id = environmentId, reason }));
        return ResponseInterpreter.Interpret<BlocklistEntry>(res);
    }

    public async Task<List<BlocklistEntry>> ListAsync()
    {
        var res = await _transport.SendAsync(new TransportRequest(HttpMethod.Get, "/api/v1/admin/blocklist"));
        return ResponseInterpreter.Interpret<List<BlocklistEntry>>(res);
    }

    public async Task UnblockAsync(string entryId)
    {
        var res = await _transport.SendAsync(new TransportRequest(
            HttpMethod.Delete,
            $"/api/v1/admin/blocklist/{System.Uri.EscapeDataString(entryId)}"));
        ResponseInterpreter.Interpret<System.Text.Json.JsonElement>(res);
    }
}
