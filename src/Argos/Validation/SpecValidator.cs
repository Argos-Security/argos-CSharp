using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Argos.Validation;

public class SpecValidationViolation
{
    public string Type { get; set; } = "";
    public string? Field { get; set; }
    public string Message { get; set; } = "";
    public int Severity { get; set; }
}

public class SpecValidationResult
{
    public bool Valid { get; set; } = true;
    public bool RouteMatched { get; set; }
    public string? MatchedPath { get; set; }
    public List<SpecValidationViolation> Violations { get; set; } = new();
}

/// <summary>
/// Fetches the Argos OpenAPI document from <c>/api/v1/spec</c> on demand,
/// caches it for an hour, and validates outbound payloads locally before
/// they hit <c>/api/v1/ingest</c>. Mirrors the Go reference implementation.
/// Fails open: any error during fetch/parse/validate is logged and yields a
/// permissive result.
/// </summary>
public class SpecValidator
{
    private readonly string _baseUrl;
    private readonly string _apiKey;
    private readonly HttpClient _http;
    private readonly TimeSpan _ttl;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private List<CompiledPath>? _paths;
    private DateTime? _lastFetch;
    private bool _loaded;

    private class CompiledPath
    {
        public string Template { get; set; } = "";
        public Regex Pattern { get; set; } = new("");
        public Dictionary<string, JsonElement> Operations { get; set; } = new();
    }

    public SpecValidator(string baseUrl, string apiKey, HttpClient httpClient, TimeSpan? ttl = null)
    {
        _baseUrl = baseUrl?.TrimEnd('/') ?? "";
        _apiKey = apiKey ?? "";
        _http = httpClient;
        _ttl = ttl ?? TimeSpan.FromHours(1);
    }

    public bool IsLoaded => _loaded;
    public DateTime? LastFetch => _lastFetch;
    public int PathCount => _paths?.Count ?? 0;

    /// <summary>
    /// Eagerly fetch the spec. Swallows errors; <see cref="ValidateAsync"/>
    /// retries on demand.
    /// </summary>
    public async Task InitializeAsync()
    {
        try { await FetchAndLoadAsync(); }
        catch (Exception e) { Debug.WriteLine($"[Argos-SDK] Spec validator will retry/initialize on demand: {e.Message}"); }
    }

    private async Task FetchAndLoadAsync()
    {
        var uri = new Uri($"{_baseUrl}/api/v1/spec");
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrEmpty(_apiKey)) req.Headers.Add("X-API-Key", _apiKey);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var res = await _http.SendAsync(req, cts.Token);
        if (!res.IsSuccessStatusCode)
            throw new Exception($"failed to fetch spec: status {(int)res.StatusCode}");

        var body = await res.Content.ReadAsStringAsync();
        using var envelope = JsonDocument.Parse(body);
        if (!envelope.RootElement.TryGetProperty("spec", out var specEl))
            throw new Exception("fetched empty openapi spec");

        JsonDocument specDoc;
        if (specEl.ValueKind == JsonValueKind.String)
        {
            var s = specEl.GetString();
            if (string.IsNullOrEmpty(s)) throw new Exception("fetched empty openapi spec");
            specDoc = JsonDocument.Parse(s);
        }
        else
        {
            specDoc = JsonDocument.Parse(specEl.GetRawText());
        }

        var paths = new List<CompiledPath>();
        if (specDoc.RootElement.TryGetProperty("paths", out var pathsEl) &&
            pathsEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in pathsEl.EnumerateObject())
            {
                var ops = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
                if (p.Value.ValueKind == JsonValueKind.Object)
                {
                    foreach (var op in p.Value.EnumerateObject())
                    {
                        ops[op.Name.ToLowerInvariant()] = op.Value.Clone();
                    }
                }
                paths.Add(new CompiledPath
                {
                    Template = p.Name,
                    Pattern = TemplateToRegex(p.Name),
                    Operations = ops,
                });
            }
        }

        await _lock.WaitAsync();
        try
        {
            _paths = paths;
            _lastFetch = DateTime.UtcNow;
            _loaded = true;
        }
        finally { _lock.Release(); }

        specDoc.Dispose();
        Debug.WriteLine($"[Argos-SDK] OpenAPI spec loaded ({paths.Count} paths)");
    }

    private async Task EnsureFreshAsync()
    {
        var stale = !_loaded || _lastFetch == null || DateTime.UtcNow - _lastFetch.Value > _ttl;
        if (!stale) return;

        try { await FetchAndLoadAsync(); }
        catch (Exception e)
        {
            Debug.WriteLine($"[Argos-SDK] Background spec refresh failed: {e.Message}");
            // Retry in ~5 min
            _lastFetch = DateTime.UtcNow - _ttl + TimeSpan.FromMinutes(5);
        }
    }

    /// <summary>
    /// Validates a single outbound request. Returns <c>null</c> when the spec
    /// has not been successfully loaded — callers should treat this as
    /// "validation skipped".
    /// </summary>
    public async Task<SpecValidationResult?> ValidateAsync(
        string method,
        string path,
        IDictionary<string, string>? headers = null,
        IDictionary<string, string>? query = null,
        string? body = null)
    {
        await EnsureFreshAsync();
        if (!_loaded || _paths == null) return null;

        var normalizedMethod = (method ?? "").ToLowerInvariant();

        CompiledPath? matched = null;
        foreach (var cp in _paths)
        {
            if (cp.Pattern.IsMatch(path ?? ""))
            {
                matched = cp;
                break;
            }
        }

        if (matched == null)
        {
            return new SpecValidationResult
            {
                Valid = false,
                RouteMatched = false,
                Violations = new List<SpecValidationViolation>
                {
                    new() { Type = "UNKNOWN_ROUTE", Message = "No route matched in spec", Severity = 80 },
                },
            };
        }

        if (!matched.Operations.TryGetValue(normalizedMethod, out var operation))
        {
            return new SpecValidationResult
            {
                Valid = false,
                RouteMatched = true,
                MatchedPath = matched.Template,
                Violations = new List<SpecValidationViolation>
                {
                    new()
                    {
                        Type = "UNKNOWN_ROUTE",
                        Message = $"Method {(method ?? "").ToUpperInvariant()} not allowed for {matched.Template}",
                        Severity = 80,
                    },
                },
            };
        }

        var violations = new List<SpecValidationViolation>();

        var hasJsonBody = false;
        if (operation.ValueKind == JsonValueKind.Object &&
            operation.TryGetProperty("requestBody", out var reqBody) &&
            reqBody.ValueKind == JsonValueKind.Object &&
            reqBody.TryGetProperty("content", out var content) &&
            content.ValueKind == JsonValueKind.Object &&
            content.TryGetProperty("application/json", out _))
        {
            hasJsonBody = true;
        }

        if (hasJsonBody && !string.IsNullOrEmpty(body))
        {
            try
            {
                using var _ = JsonDocument.Parse(body);
            }
            catch (JsonException e)
            {
                violations.Add(new SpecValidationViolation
                {
                    Type = "INVALID_BODY",
                    Message = $"Body is not valid JSON: {e.Message}",
                    Severity = 50,
                });
            }
        }

        return new SpecValidationResult
        {
            Valid = violations.Count == 0,
            RouteMatched = true,
            MatchedPath = matched.Template,
            Violations = violations,
        };
    }

    private static Regex TemplateToRegex(string template)
    {
        var pattern = Regex.Replace(template, "\\{[^}]+\\}", "([^/]+)");
        return new Regex($"^{pattern}$", RegexOptions.Compiled);
    }
}
