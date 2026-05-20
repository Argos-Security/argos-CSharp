using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Argos.Domain.Caching;
using Argos.Domain.Resilience;
using Argos.Models;
using Argos.Ports.Outbound;

namespace Argos.Application.UseCases;

/// <summary>
/// Decides whether an IP / user is currently blocked.
/// Reads cache first; only hits transport when missing or stale, and
/// short-circuits to "not blocked" when the circuit breaker is open.
/// </summary>
public class CheckAccessUseCase
{
    private readonly IArgosTransport _transport;
    private readonly BlocklistCache  _cache;
    private readonly CircuitBreaker  _breaker;

    public CheckAccessUseCase(IArgosTransport transport, BlocklistCache cache, CircuitBreaker breaker)
    {
        _transport = transport;
        _cache     = cache;
        _breaker   = breaker;
    }

    public Task<(bool Blocked, string? Reason)> IsIpBlockedAsync(string ip) =>
        QueryAsync($"ip:{ip}", $"/api/v1/admin/blocklist/ip/check?ip={Uri.EscapeDataString(ip)}");

    public Task<(bool Blocked, string? Reason)> IsUserBlockedAsync(string userId) =>
        QueryAsync($"user:{userId}", $"/api/v1/admin/blocklist/user/check?user_id={Uri.EscapeDataString(userId)}");

    public async Task<BlockStatus> CheckAccessAsync(string? ip, string? userId)
    {
        var status = new BlockStatus();

        if (!string.IsNullOrEmpty(ip))
        {
            var (blocked, reason) = await IsIpBlockedAsync(ip!);
            if (blocked)
            {
                status.IpBlocked = true; status.IpReason = reason;
                status.Blocked = true;   status.BlockReason = reason;
            }
        }

        if (!string.IsNullOrEmpty(userId))
        {
            var (blocked, reason) = await IsUserBlockedAsync(userId!);
            if (blocked)
            {
                status.UserBlocked = true; status.UserReason = reason;
                status.Blocked = true;
                status.BlockReason = string.IsNullOrEmpty(status.BlockReason)
                    ? reason
                    : $"{status.BlockReason}; {reason}";
            }
        }
        return status;
    }

    private async Task<(bool Blocked, string? Reason)> QueryAsync(string cacheKey, string endpoint)
    {
        var cached = _cache.Get(cacheKey);
        if (cached.Found) return (cached.Blocked, cached.Reason);
        if (_breaker.IsOpen()) return (false, null);

        try
        {
            var res = await _transport.SendAsync(new TransportRequest(HttpMethod.Get, endpoint));
            var element = ResponseInterpreter.Interpret<JsonElement>(res);
            var blocked = element.TryGetProperty("blocked", out var b) && b.GetBoolean();
            var reason  = element.TryGetProperty("reason",  out var r) ? r.GetString() : null;
            _cache.Set(cacheKey, blocked, reason);
            return (blocked, reason);
        }
        catch { return (false, null); }
    }
}
