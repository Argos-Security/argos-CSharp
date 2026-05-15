using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Argos;

namespace Argos.AspNet;

public class ArgosMessageHandlerConfig
{
    public string Mode { get; set; } = "async";
    public bool IncludeHeaders { get; set; } = false;
    public bool IncludeBody { get; set; } = false;
    public List<string> ExcludePaths { get; set; } = new List<string>();
    public string IdentityHeader { get; set; } = "X-User-ID";
    public bool CheckBlocklist { get; set; } = true;
}

public class ArgosMessageHandler : DelegatingHandler
{
    private readonly IArgosClient _client;
    private readonly ArgosMessageHandlerConfig _config;

    public ArgosMessageHandler(IArgosClient client, ArgosMessageHandlerConfig? config = null)
    {
        _client = client;
        _config = config ?? new ArgosMessageHandlerConfig();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? "";
        if (_config.ExcludePaths.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            return await base.SendAsync(request, cancellationToken);
        }

        var clientIp = GetClientIp(request);
        var userId = GetUserId(request);

        if (_config.CheckBlocklist)
        {
            var status = await _client.CheckAccessAsync(clientIp, userId);
            if (status.Blocked)
            {
                var reason = status.BlockReason ?? "Access blocked by security policy";
                var errorResponse = request.CreateResponse(HttpStatusCode.Forbidden);
                errorResponse.Headers.Add("X-Argos-Verdict", "BLOCK");
                errorResponse.Headers.Add("X-Argos-Reason", reason);
                errorResponse.Content = new StringContent(JsonSerializer.Serialize(new { error = "blocked", reason }), Encoding.UTF8, "application/json");
                return errorResponse;
            }
        }

        var payload = await BuildPayloadAsync(request, clientIp, userId);
        var metadata = new Dictionary<string, string> { { "source", $"middleware-aspnet-{_config.Mode}" } };

        if ("sync".Equals(_config.Mode, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var eventResult = await _client.IngestAsync(payload, metadata);
                var verdict = eventResult.GetVerdict();

                if ("BLOCK".Equals(verdict, StringComparison.OrdinalIgnoreCase))
                {
                    var reason = eventResult.Decision?.Reason ?? "Request blocked by security policy";
                    var errorResponse = request.CreateResponse(HttpStatusCode.Forbidden);
                    errorResponse.Headers.Add("X-Argos-Verdict", "BLOCK");
                    errorResponse.Headers.Add("X-Argos-Reason", reason);
                    errorResponse.Content = new StringContent(JsonSerializer.Serialize(new { error = "blocked", reason }), Encoding.UTF8, "application/json");
                    return errorResponse;
                }

                var response = await base.SendAsync(request, cancellationToken);
                response.Headers.Add("X-Argos-Verdict", verdict);
                if (eventResult.Decision != null && !string.IsNullOrEmpty(eventResult.Decision.Reason))
                {
                    response.Headers.Add("X-Argos-Reason", eventResult.Decision.Reason);
                }
                return response;
            }
            catch (Exception ex)
            {
                var response = await base.SendAsync(request, cancellationToken);
                response.Headers.Add("X-Argos-Error", ex.Message);
                return response;
            }
        }
        else
        {
            _client.QueueEvent(payload, metadata);
            var response = await base.SendAsync(request, cancellationToken);
            response.Headers.Add("X-Argos-Verdict", "allow");
            response.Headers.Add("X-Argos-Reason", "async_pending");
            return response;
        }
    }

    private string GetClientIp(HttpRequestMessage request)
    {
        var trustedProxies = _client.Config.TrustedProxies;

        if (request.Headers.TryGetValues("X-Forwarded-For", out var xffValues))
        {
            var ips = xffValues.FirstOrDefault()?.Split(',').Select(x => x.Trim()).ToList() ?? new List<string>();
            for (int i = ips.Count - 1; i >= 0; i--)
            {
                var ip = ips[i];
                if (!trustedProxies.Contains(ip)) return ip;
            }
            if (ips.Count > 0) return ips[0];
        }

        if (request.Headers.TryGetValues("X-Real-IP", out var xriValues))
        {
            var ip = xriValues.FirstOrDefault();
            if (ip != null && !trustedProxies.Contains(ip)) return ip;
        }

        if (request.Properties.TryGetValue("System.ServiceModel.Channels.RemoteEndpointMessageProperty", out var prop))
        {
            // Reflection or dynamic can be used here in a real scenario, or casting if referencing System.ServiceModel
            // For simplicity in this demo wrapper, we return a placeholder.
            return "127.0.0.1";
        }

        return "127.0.0.1";
    }

    private string GetUserId(HttpRequestMessage request)
    {
        if (request.Headers.TryGetValues(_config.IdentityHeader, out var idValues)) return idValues.FirstOrDefault() ?? "anonymous";
        string[] commonHeaders = { "X-Auth-User-ID", "Remote-User", "X-Authenticated-User" };
        foreach (var h in commonHeaders)
        {
            if (request.Headers.TryGetValues(h, out var uid)) return uid.FirstOrDefault() ?? "anonymous";
        }
        return "anonymous";
    }

    private async Task<Dictionary<string, object>> BuildPayloadAsync(HttpRequestMessage request, string clientIp, string userId)
    {
        var eventData = new Dictionary<string, object>
        {
            { "type", "http_request" },
            { "method", request.Method.ToString() },
            { "path", request.RequestUri?.AbsolutePath ?? "" },
            { "timestamp", DateTime.UtcNow.ToString("o") }
        };

        var actor = new Dictionary<string, object>
        {
            { "user_id", userId },
            { "ip", clientIp },
            { "ua", request.Headers.UserAgent.ToString() }
        };

        var data = new Dictionary<string, object>();

        if (_config.IncludeHeaders)
        {
            var headers = new Dictionary<string, string>();
            foreach (var h in request.Headers) headers[h.Key] = string.Join(",", h.Value);
            data["headers"] = headers;
        }

        var query = new Dictionary<string, string>();
        if (request.RequestUri != null)
        {
            var qParams = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            foreach (var key in qParams.AllKeys)
            {
                if (key != null) query[key] = qParams[key];
            }
        }
        data["query"] = query;

        bool isAjax = false;
        if (request.Headers.TryGetValues("X-Requested-With", out var rw)) isAjax = rw.Contains("XMLHttpRequest");
        if (request.Headers.Accept.Any(a => a.MediaType == "application/json")) isAjax = true;
        data["is_ajax"] = isAjax;

        if (_config.IncludeBody && request.Content != null)
        {
            data["content_length"] = request.Content.Headers.ContentLength ?? 0;
            var body = await request.Content.ReadAsStringAsync();
            data["body"] = body;
        }

        return new Dictionary<string, object> { { "event", eventData }, { "actor", actor }, { "data", data } };
    }
}
