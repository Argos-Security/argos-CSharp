using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Argos.AspNetCore;

public class ArgosMiddlewareConfig
{
    public string Mode { get; set; } = "async";
    public bool IncludeHeaders { get; set; } = false;
    public bool IncludeBody { get; set; } = false;
    public List<string> ExcludePaths { get; set; } = new();
    public string IdentityHeader { get; set; } = "X-User-ID";
    public bool CheckBlocklist { get; set; } = true;
}

public class ArgosMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IArgosClient _client;
    private readonly ArgosMiddlewareConfig _config;

    public ArgosMiddleware(RequestDelegate next, IArgosClient client, ArgosMiddlewareConfig config)
    {
        _next = next;
        _client = client;
        _config = config;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";
        if (_config.ExcludePaths.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            await _next(context);
            return;
        }

        var clientIp = GetClientIp(context);
        var userId = GetUserId(context);

        if (_config.CheckBlocklist)
        {
            var status = await _client.CheckAccessAsync(clientIp, userId);
            if (status.Blocked)
            {
                var reason = status.BlockReason ?? "Access blocked by security policy";
                context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                context.Response.Headers.Append("X-Argos-Verdict", "BLOCK");
                context.Response.Headers.Append("X-Argos-Reason", reason);
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(JsonSerializer.Serialize(new { error = "blocked", reason }));
                return;
            }
        }

        var payload = await BuildPayloadAsync(context, clientIp, userId);
        var metadata = new Dictionary<string, string> { { "source", $"middleware-aspnetcore-{_config.Mode}" } };

        if ("sync".Equals(_config.Mode, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var eventResult = await _client.IngestAsync(payload, metadata);
                context.Items["argos_event"] = eventResult;
                var verdict = eventResult.GetVerdict();

                if ("BLOCK".Equals(verdict, StringComparison.OrdinalIgnoreCase))
                {
                    var reason = eventResult.Decision?.Reason ?? "Request blocked by security policy";
                    context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                    context.Response.Headers.Append("X-Argos-Verdict", "BLOCK");
                    context.Response.Headers.Append("X-Argos-Reason", reason);
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsync(JsonSerializer.Serialize(new { error = "blocked", reason }));
                    return;
                }

                context.Response.Headers.Append("X-Argos-Verdict", verdict);
                if (eventResult.Decision != null && !string.IsNullOrEmpty(eventResult.Decision.Reason))
                {
                    context.Response.Headers.Append("X-Argos-Reason", eventResult.Decision.Reason);
                }
            }
            catch (Exception ex)
            {
                context.Response.Headers.Append("X-Argos-Error", ex.Message);
            }
        }
        else
        {
            _client.QueueEvent(payload, metadata);
            context.Response.Headers.Append("X-Argos-Verdict", "allow");
            context.Response.Headers.Append("X-Argos-Reason", "async_pending");
        }

        await _next(context);
    }

    private string GetClientIp(HttpContext context)
    {
        var trustedProxies = _client.Config.TrustedProxies;

        if (context.Request.Headers.TryGetValue("X-Forwarded-For", out var xff))
        {
            var ips = xff.ToString().Split(',').Select(x => x.Trim()).ToList();
            for (int i = ips.Count - 1; i >= 0; i--)
            {
                var ip = ips[i];
                if (!trustedProxies.Contains(ip)) return ip;
            }
            return ips[0];
        }

        if (context.Request.Headers.TryGetValue("X-Real-IP", out var xri))
        {
            var ip = xri.ToString();
            if (!trustedProxies.Contains(ip)) return ip;
        }

        return context.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
    }

    private string GetUserId(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue(_config.IdentityHeader, out var userId)) return userId.ToString();
        string[] commonHeaders = { "X-Auth-User-ID", "Remote-User", "X-Authenticated-User" };
        foreach (var h in commonHeaders)
        {
            if (context.Request.Headers.TryGetValue(h, out var uid)) return uid.ToString();
        }
        return "anonymous";
    }

    private async Task<Dictionary<string, object>> BuildPayloadAsync(HttpContext context, string clientIp, string userId)
    {
        var req = context.Request;
        var eventData = new Dictionary<string, object>
        {
            { "type", "http_request" },
            { "method", req.Method },
            { "path", req.Path.Value ?? "" },
            { "timestamp", DateTime.UtcNow.ToString("o") }
        };

        var actor = new Dictionary<string, object>
        {
            { "user_id", userId },
            { "ip", clientIp },
            { "ua", req.Headers.TryGetValue("User-Agent", out var ua) ? ua.ToString() : "" }
        };

        var data = new Dictionary<string, object>();

        if (_config.IncludeHeaders)
        {
            var headers = new Dictionary<string, string>();
            foreach (var h in req.Headers) headers[h.Key] = h.Value.ToString();
            data["headers"] = headers;
        }

        var query = new Dictionary<string, string>();
        foreach (var q in req.Query) query[q.Key] = q.Value.ToString();
        data["query"] = query;

        bool isAjax = req.Headers.TryGetValue("X-Requested-With", out var rw) && rw == "XMLHttpRequest" || 
                      req.Headers.TryGetValue("Accept", out var ac) && ac.ToString().Contains("application/json");
        data["is_ajax"] = isAjax;
        data["content_length"] = req.ContentLength ?? 0;

        if (_config.IncludeBody && req.ContentLength > 0 && req.Body.CanRead)
        {
            req.EnableBuffering();
            using var reader = new StreamReader(req.Body, Encoding.UTF8, leaveOpen: true);
            data["body"] = await reader.ReadToEndAsync();
            req.Body.Position = 0;
        }

        return new Dictionary<string, object> { { "event", eventData }, { "actor", actor }, { "data", data } };
    }
}
