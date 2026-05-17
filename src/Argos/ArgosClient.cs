using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Argos.Core;
using Argos.Exceptions;
using Argos.Models;

namespace Argos;

public class ArgosClient : IArgosClient
{
    private readonly HttpClient _httpClient;
    private readonly bool _disposeHttpClient;
    private readonly CircuitBreaker _circuitBreaker;
    private readonly RetryCalculator _retryCalculator;
    private readonly BlocklistCache _blocklistCache;
    private readonly Validation.SpecValidator _specValidator;

    private readonly ConcurrentQueue<(Dictionary<string, object> Payload, Dictionary<string, string> Metadata)> _eventQueue = new();
    private Timer? _flushTimer;
    private readonly SemaphoreSlim _flushLock = new(1, 1);

    public ArgosConfig Config { get; }
    public Validation.SpecValidator SpecValidator => _specValidator;

    public ArgosClient(ArgosConfig config, HttpClient? httpClient = null)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        
        _httpClient = httpClient ?? new HttpClient();
        _disposeHttpClient = httpClient == null;
        
        _httpClient.BaseAddress = new Uri(Config.BaseUrl);
        _httpClient.Timeout = Config.Timeout;
        
        _circuitBreaker = new CircuitBreaker(Config.CircuitBreakerThreshold, Config.CircuitBreakerTimeout);
        _retryCalculator = new RetryCalculator(Config);
        _blocklistCache = new BlocklistCache(Config.BlocklistCacheTTL);
        _specValidator = new Validation.SpecValidator(Config.BaseUrl, Config.ApiKey, _httpClient);

        // Background spec fetch — never blocks construction
        _ = _specValidator.InitializeAsync();

        if (Config.FlushInterval > TimeSpan.Zero)
        {
            _flushTimer = new Timer(_ => _ = FlushQueueAsync(), null, Config.FlushInterval, Config.FlushInterval);
        }
    }

    public async Task InitializeAsync()
    {
        if (!string.IsNullOrEmpty(Config.EnvironmentId)) return;

        try
        {
            var response = await RequestAsync<JsonElement>(HttpMethod.Get, "/api/v1/me");
            if (response.TryGetProperty("environment_id", out var envIdElement))
            {
                Config.EnvironmentId = envIdElement.GetString() ?? string.Empty;
            }
        }
        catch { /* best effort */ }
    }

    private Dictionary<string, string> NormalizeMetadata(Dictionary<string, object> payload, Dictionary<string, string>? metadata)
    {
        var m = metadata != null ? new Dictionary<string, string>(metadata) : new Dictionary<string, string>();

        if (!m.ContainsKey("env_id") && !string.IsNullOrEmpty(Config.EnvironmentId)) m["env_id"] = Config.EnvironmentId;

        if (!m.ContainsKey("client_ip"))
        {
            if (m.TryGetValue("ipAddress", out var ipAddr)) m["client_ip"] = ipAddr;
            else if (payload.TryGetValue("ip_address", out var pIp) && pIp is string pIpStr) m["client_ip"] = pIpStr;
            else if (payload.TryGetValue("actor", out var pActor) && pActor is Dictionary<string, object> pActorDict && pActorDict.TryGetValue("ip", out var aIp) && aIp is string aIpStr) m["client_ip"] = aIpStr;
        }

        if (!m.ContainsKey("externalID") && !m.ContainsKey("external_id"))
        {
            var userId = "anonymous";
            if (payload.TryGetValue("user_id", out var pUid) && pUid is string pUidStr) userId = pUidStr;
            else if (payload.TryGetValue("actor", out var pActor) && pActor is Dictionary<string, object> pActorDict && pActorDict.TryGetValue("user_id", out var aUid) && aUid is string aUidStr) userId = aUidStr;
            m["externalID"] = userId;
        }

        return m;
    }

    public async Task<Event> IngestAsync(Dictionary<string, object> payload, Dictionary<string, string>? metadata = null)
    {
        if (_circuitBreaker.IsOpen()) throw new ArgosCircuitOpenException();

        var normalizedMetadata = NormalizeMetadata(payload, metadata);
        Validation.MetadataValidator.Validate(normalizedMetadata);
        await ValidateSpecLocallyAsync(payload, normalizedMetadata);

        var data = new { payload, metadata = normalizedMetadata };
        var response = await RequestAsync<Event>(HttpMethod.Post, "/api/v1/ingest", data);
        response.Payload = payload;

        if (Config.AutoBlockOnBlock && "BLOCK".Equals(response.GetVerdict(), StringComparison.OrdinalIgnoreCase))
        {
            if (normalizedMetadata.TryGetValue("client_ip", out var clientIp) && normalizedMetadata.TryGetValue("env_id", out var envId))
            {
                // Immediately update the local cache so the NEXT request is blocked right away
                // without waiting for the async BlockIpAsync call to complete
                _blocklistCache.Set($"ip:{clientIp}", true, "Auto-blocked: BLOCK verdict");

                _ = BlockIpAsync(clientIp, envId, "Auto-blocked: BLOCK verdict").ContinueWith(t => 
                {
                    if (t.IsFaulted)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Argos] Auto-block failed for IP {clientIp}: {t.Exception?.Message}");
                    }
                });
            }
        }

        return response;
    }

    public async Task<List<Event>> IngestBatchAsync(List<Dictionary<string, object>> payloads, List<Dictionary<string, string>>? metadatas = null)
    {
        if (_circuitBreaker.IsOpen()) throw new ArgosCircuitOpenException();

        var packets = payloads.Select((p, i) => {
            var m = NormalizeMetadata(p, metadatas != null && i < metadatas.Count ? metadatas[i] : null);
            Validation.MetadataValidator.Validate(m);
            return new { payload = p, metadata = m };
        }).ToList();

        var response = await RequestAsync<JsonElement>(HttpMethod.Post, "/api/v1/ingest/batch", new { events = packets });
        
        var result = new List<Event>();
        if (response.TryGetProperty("event_ids", out var eventIdsElement) && eventIdsElement.ValueKind == JsonValueKind.Array)
        {
            for (int i = 0; i < eventIdsElement.GetArrayLength(); i++)
            {
                var id = eventIdsElement[i].GetString() ?? "";
                result.Add(new Event { Id = id, EventId = id, Signal = "ACCEPTED", Payload = payloads[i] });
            }
        }
        
        return result;
    }

    public async Task<Decision> GetDecisionAsync(string eventId) => await RequestAsync<Decision>(HttpMethod.Get, $"/api/v1/events/{Uri.EscapeDataString(eventId)}/decision");

    public void QueueEvent(Dictionary<string, object> payload, Dictionary<string, string>? metadata = null)
    {
        if (_eventQueue.Count >= Config.QueueSize) _eventQueue.TryDequeue(out _);
        _eventQueue.Enqueue((payload, metadata ?? new Dictionary<string, string>()));
    }

    public async Task<List<Event>> FlushQueueAsync()
    {
        if (_eventQueue.IsEmpty) return new List<Event>();
        if (!await _flushLock.WaitAsync(0)) return new List<Event>();

        try
        {
            var payloads = new List<Dictionary<string, object>>();
            var metadatas = new List<Dictionary<string, string>>();

            while (_eventQueue.TryDequeue(out var item))
            {
                payloads.Add(item.Payload);
                metadatas.Add(item.Metadata);
            }

            if (payloads.Count == 0) return new List<Event>();
            return await IngestBatchAsync(payloads, metadatas);
        }
        catch
        {
            return new List<Event>();
        }
        finally { _flushLock.Release(); }
    }

    public async Task<(bool Blocked, string? Reason)> IsBlockedAsync(string ip)
    {
        var cacheKey = $"ip:{ip}";
        var cached = _blocklistCache.Get(cacheKey);
        if (cached.Found) return (cached.Blocked, cached.Reason);

        if (_circuitBreaker.IsOpen()) return (false, null);

        try
        {
            var response = await RequestAsync<JsonElement>(HttpMethod.Get, $"/api/v1/admin/blocklist/ip/check?ip={Uri.EscapeDataString(ip)}");
            var blocked = response.TryGetProperty("blocked", out var b) && b.GetBoolean();
            var reason = response.TryGetProperty("reason", out var r) ? r.GetString() : null;
            _blocklistCache.Set(cacheKey, blocked, reason);
            return (blocked, reason);
        }
        catch { return (false, null); }
    }

    public async Task<(bool Blocked, string? Reason)> IsUserBlockedAsync(string userId)
    {
        var cacheKey = $"user:{userId}";
        var cached = _blocklistCache.Get(cacheKey);
        if (cached.Found) return (cached.Blocked, cached.Reason);

        if (_circuitBreaker.IsOpen()) return (false, null);

        try
        {
            var response = await RequestAsync<JsonElement>(HttpMethod.Get, $"/api/v1/admin/blocklist/user/check?user_id={Uri.EscapeDataString(userId)}");
            var blocked = response.TryGetProperty("blocked", out var b) && b.GetBoolean();
            var reason = response.TryGetProperty("reason", out var r) ? r.GetString() : null;
            _blocklistCache.Set(cacheKey, blocked, reason);
            return (blocked, reason);
        }
        catch { return (false, null); }
    }

    public async Task<BlockStatus> CheckAccessAsync(string? ip = null, string? userId = null)
    {
        var status = new BlockStatus();

        if (!string.IsNullOrEmpty(ip))
        {
            var (blocked, reason) = await IsBlockedAsync(ip);
            if (blocked)
            {
                status.IpBlocked = true; status.IpReason = reason; status.Blocked = true; status.BlockReason = reason;
            }
        }

        if (!string.IsNullOrEmpty(userId))
        {
            var (blocked, reason) = await IsUserBlockedAsync(userId);
            if (blocked)
            {
                status.UserBlocked = true; status.UserReason = reason; status.Blocked = true;
                status.BlockReason = string.IsNullOrEmpty(status.BlockReason) ? reason : $"{status.BlockReason}; {reason}";
            }
        }
        return status;
    }

    public async Task<List<BlocklistEntry>> GetBlocklistAsync() => await RequestAsync<List<BlocklistEntry>>(HttpMethod.Get, "/api/v1/admin/blocklist");
    public async Task<BlocklistEntry> BlockIpAsync(string ip, string environmentId, string? reason = null) => await RequestAsync<BlocklistEntry>(HttpMethod.Post, "/api/v1/admin/blocklist", new { type = "ip", value = ip, environment_id = environmentId, reason });
    public async Task<BlocklistEntry> BlockUserAsync(string userId, string environmentId, string? reason = null) => await RequestAsync<BlocklistEntry>(HttpMethod.Post, "/api/v1/admin/blocklist", new { type = "user", value = userId, environment_id = environmentId, reason });
    public async Task UnblockAsync(string entryId) => await RequestAsync<JsonElement>(HttpMethod.Delete, $"/api/v1/admin/blocklist/{Uri.EscapeDataString(entryId)}");
    public async Task<bool> HealthCheckAsync()
    {
        try { await RequestAsync<JsonElement>(HttpMethod.Get, "/health"); return true; }
        catch { return false; }
    }

    private async Task<T> RequestAsync<T>(HttpMethod method, string endpoint, object? body = null)
    {
        Exception? lastError = null;

        for (int attempt = 0; attempt <= Config.MaxRetries; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(method, endpoint);
                request.Headers.Add("X-API-Key", Config.ApiKey);
                request.Headers.Add("User-Agent", "Argos-DotNet-SDK/1.0.0");
                request.Headers.Add("X-Argos-Schema-Version", "2");
                if (!string.IsNullOrEmpty(Config.EnvironmentId)) request.Headers.Add("X-Environment-ID", Config.EnvironmentId);

                if (body != null)
                {
                    var json = JsonSerializer.Serialize(body);
                    request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                }

                using var response = await _httpClient.SendAsync(request);
                _circuitBreaker.RecordSuccess();
                var content = await response.Content.ReadAsStringAsync();

                if (response.IsSuccessStatusCode)
                {
                    if (typeof(T) == typeof(JsonElement))
                    {
                        if (string.IsNullOrWhiteSpace(content)) return default!;
                        return (T)(object)JsonDocument.Parse(content).RootElement;
                    }
                    return JsonSerializer.Deserialize<T>(content, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new ArgosException("Failed to deserialize response");
                }

                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) throw new ArgosAuthenticationException("Invalid API key", (int)response.StatusCode, content);
                if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
                {
                    // 403 on ingest = BLOCK verdict from the ML engine.
                    // Always try to deserialize as Event and set Signal=BLOCK as fallback.
                    if (typeof(T) == typeof(Event))
                    {
                        try
                        {
                            var evt = JsonSerializer.Deserialize<Event>(content, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                            if (evt != null)
                            {
                                // Ensure the BLOCK signal is set even if the field name differs
                                if (string.IsNullOrEmpty(evt.Signal))
                                {
                                    evt.Signal = "BLOCK";
                                }
                                return (T)(object)evt;
                            }
                        }
                        catch { /* fall through */ }
                        // Return a synthetic BLOCK event so middleware always blocks correctly
                        return (T)(object)new Event { Signal = "BLOCK", Decision = new Models.Decision { Verdict = "BLOCK", Reason = "Blocked by Argos security policy" } };
                    }
                    // For non-Event types (e.g., JsonElement), try to parse first
                    try
                    {
                        var doc = JsonDocument.Parse(content);
                        if (typeof(T) == typeof(JsonElement)) return (T)(object)doc.RootElement;
                    }
                    catch { /* ignore */ }
                    throw new ArgosAuthenticationException("Access denied", (int)response.StatusCode, content);
                }
                if ((int)response.StatusCode == 429)
                {
                    double retryAfter = 60.0;
                    if (response.Headers.TryGetValues("Retry-After", out var raValues) && double.TryParse(raValues.FirstOrDefault(), out var ra)) retryAfter = ra;
                    throw new ArgosRateLimitException("Rate limit exceeded", (int)response.StatusCode, content, retryAfter);
                }

                if ((int)response.StatusCode >= 500) throw new ArgosException($"Server error: {(int)response.StatusCode}", (int)response.StatusCode, content);
                throw new ArgosException($"API error: {(int)response.StatusCode}", (int)response.StatusCode, content);
            }
            catch (Exception ex)
            {
                if (ex is ArgosAuthenticationException || ex is ArgosRateLimitException) throw;
                lastError = ex;
                if (ex is HttpRequestException || ex is TaskCanceledException)
                {
                    if (attempt < Config.MaxRetries)
                    {
                        await Task.Delay(_retryCalculator.CalculateDelay(attempt + 1));
                        continue;
                    }
                }
                _circuitBreaker.RecordFailure();
                throw new ArgosException($"Request failed: {ex.Message}", innerException: ex);
            }
        }
        throw lastError ?? new ArgosException("Unknown error occurred");
    }

    private async Task ValidateSpecLocallyAsync(Dictionary<string, object> payload, Dictionary<string, string> meta)
    {
        try
        {
            if (!payload.TryGetValue("event", out var eventObj) || eventObj is not Dictionary<string, object> evt) return;
            if (!evt.TryGetValue("method", out var methodObj) || methodObj is not string method) return;
            if (!evt.TryGetValue("path", out var pathObj) || pathObj is not string path) return;

            IDictionary<string, string>? headers = null;
            IDictionary<string, string>? query = null;
            string? body = null;
            if (payload.TryGetValue("data", out var dataObj) && dataObj is Dictionary<string, object> data)
            {
                if (data.TryGetValue("headers", out var hObj) && hObj is Dictionary<string, string> h) headers = h;
                if (data.TryGetValue("query", out var qObj) && qObj is Dictionary<string, string> q) query = q;
                if (data.TryGetValue("body", out var bObj) && bObj is string b) body = b;
            }

            var result = await _specValidator.ValidateAsync(method, path, headers, query, body);
            if (result != null)
            {
                meta["sdk_validation"] = JsonSerializer.Serialize(result, new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
                });
            }
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine($"[Argos-SDK] Event local validation error: {e.Message}");
        }
    }

    public void Dispose()
    {
        _flushTimer?.Dispose();
        FlushQueueAsync().GetAwaiter().GetResult();
        if (_disposeHttpClient) _httpClient.Dispose();
        _flushLock.Dispose();
    }
}
