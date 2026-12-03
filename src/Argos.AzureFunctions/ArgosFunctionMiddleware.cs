using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;
using Argos;

namespace Argos.AzureFunctions;

public class ArgosFunctionMiddlewareConfig
{
    public string Mode { get; set; } = "async";
    public bool IncludeHeaders { get; set; } = false;
    public bool IncludeBody { get; set; } = false;
    public List<string> ExcludePaths { get; set; } = new List<string>();
    public string IdentityHeader { get; set; } = "X-User-ID";
    public bool CheckBlocklist { get; set; } = true;
}

public class ArgosFunctionMiddleware : IFunctionsWorkerMiddleware
{
    private readonly IArgosClient _client;
    private readonly ArgosFunctionMiddlewareConfig _config;

    public ArgosFunctionMiddleware(IArgosClient client, ArgosFunctionMiddlewareConfig? config = null)
    {
        _client = client;
        _config = config ?? new ArgosFunctionMiddlewareConfig();
    }

    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        var req = await context.GetHttpRequestDataAsync();
        if (req == null)
        {
            await next(context);
            return;
        }

        var path = req.Url.AbsolutePath;
        if (_config.ExcludePaths.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            await next(context);
            return;
        }

        var clientIp = GetClientIp(req);
        var userId = GetUserId(req);

        if (_config.CheckBlocklist)
        {
            var status = await _client.CheckAccessAsync(clientIp, userId);
            if (status.Blocked)
            {
                var reason = status.BlockReason ?? "Access blocked by security policy";
                var errorResponse = req.CreateResponse(HttpStatusCode.Forbidden);
                errorResponse.Headers.Add("X-Argos-Verdict", "BLOCK");
                errorResponse.Headers.Add("X-Argos-Reason", reason);
                await errorResponse.WriteStringAsync(JsonSerializer.Serialize(new { error = "blocked", reason }));
                context.GetInvocationResult().Value = errorResponse;
                return;
            }
        }

        var payload = await BuildPayloadAsync(req, clientIp, userId);
        var metadata = new Dictionary<string, string> { { "source", $"middleware-azurefuncs-{_config.Mode}" } };

        if ("sync".Equals(_config.Mode, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var eventResult = await _client.IngestAsync(payload, metadata);
                var verdict = eventResult.GetVerdict();

                if ("BLOCK".Equals(verdict, StringComparison.OrdinalIgnoreCase))
                {
                    var reason = eventResult.Decision?.Reason ?? "Request blocked by security policy";
                    var errorResponse = req.CreateResponse(HttpStatusCode.Forbidden);
                    errorResponse.Headers.Add("X-Argos-Verdict", "BLOCK");
                    errorResponse.Headers.Add("X-Argos-Reason", reason);
                    await errorResponse.WriteStringAsync(JsonSerializer.Serialize(new { error = "blocked", reason }));
                    context.GetInvocationResult().Value = errorResponse;
                    return;
                }

                context.Items["argos_verdict"] = verdict;
                if (eventResult.Decision != null && !string.IsNullOrEmpty(eventResult.Decision.Reason))
                {
                    context.Items["argos_reason"] = eventResult.Decision.Reason;
                }
            }
            catch (Exception ex)
            {
                context.Items["argos_error"] = ex.Message;
            }
        }
        else
        {
            _client.QueueEvent(payload, metadata);
            context.Items["argos_verdict"] = "allow";
            context.Items["argos_reason"] = "async_pending";
        }

        await next(context);

        // Post-execution: we would ideally inject headers into the response here, 
        // but Azure Functions isolated worker makes modifying the response after execution slightly tricky 
        // if the function returns different types. We will leave it basic for now.
    }

    private string GetClientIp(HttpRequestData req)
    {
        var trustedProxies = _client.Config.TrustedProxies;

        if (req.Headers.TryGetValues("X-Forwarded-For", out var xffValues))
        {
            var ips = xffValues.FirstOrDefault()?.Split(',').Select(x => x.Trim()).ToList() ?? new List<string>();
            for (int i = ips.Count - 1; i >= 0; i--)
            {
                var ip = ips[i];
                if (!trustedProxies.Contains(ip)) return ip;
            }
            if (ips.Count > 0) return ips[0];
        }

        if (req.Headers.TryGetValues("X-Real-IP", out var xriValues))
        {
            var ip = xriValues.FirstOrDefault();
            if (ip != null && !trustedProxies.Contains(ip)) return ip;
        }

        // Azure functions generally pass the client IP in X-Forwarded-For
        return "127.0.0.1";
    }

    private string GetUserId(HttpRequestData req)
    {
        if (req.Headers.TryGetValues(_config.IdentityHeader, out var idValues)) return idValues.FirstOrDefault() ?? "anonymous";
        string[] commonHeaders = { "X-Auth-User-ID", "Remote-User", "X-Authenticated-User" };
        foreach (var h in commonHeaders)
        {
            if (req.Headers.TryGetValues(h, out var uid)) return uid.FirstOrDefault() ?? "anonymous";
        }
        return "anonymous";
    }

    private async Task<Dictionary<string, object>> BuildPayloadAsync(HttpRequestData req, string clientIp, string userId)
    {
        var eventData = new Dictionary<string, object>
        {
            { "type", "http_request" },
            { "method", req.Method },
            { "path", req.Url.AbsolutePath },
            { "timestamp", DateTime.UtcNow.ToString("o") }
        };

        var actor = new Dictionary<string, object>
        {
            { "user_id", userId },
            { "ip", clientIp },
            { "ua", req.Headers.TryGetValues("User-Agent", out var ua) ? ua.FirstOrDefault() ?? "" : "" }
        };

        var data = new Dictionary<string, object>();

        if (_config.IncludeHeaders)
        {
            var headers = new Dictionary<string, string>();
            foreach (var h in req.Headers) headers[h.Key] = string.Join(",", h.Value);
            data["headers"] = headers;
        }

        var query = new Dictionary<string, string>();
        var qParams = System.Web.HttpUtility.ParseQueryString(req.Url.Query);
        foreach (var key in qParams.AllKeys)
        {
            if (key != null) query[key] = qParams[key] ?? string.Empty;
        }
        data["query"] = query;

        data["is_ajax"] = false; // Simplified

        if (_config.IncludeBody && req.Body.CanRead)
        {
            using var reader = new StreamReader(req.Body, Encoding.UTF8, leaveOpen: true);
            data["body"] = await reader.ReadToEndAsync();
            req.Body.Position = 0;
        }

        return new Dictionary<string, object> { { "event", eventData }, { "actor", actor }, { "data", data } };
    }
}
