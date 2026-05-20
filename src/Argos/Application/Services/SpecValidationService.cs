using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Argos.Ports.Outbound;
using Argos.Validation;

namespace Argos.Application;

/// <summary>
/// Application-level service: owns the cached <see cref="OpenApiSpec"/>
/// (refreshed via <see cref="ISpecSource"/> with the configured TTL) and
/// delegates pure validation to <see cref="OpenApiValidator"/>.
///
/// Fails open — fetch/parse errors are reported via <see cref="IDiagnostics"/>
/// and yield a <c>null</c> validation result (callers treat as "skipped").
/// </summary>
public class SpecValidationService
{
    private readonly ISpecSource  _source;
    private readonly IClock       _clock;
    private readonly IDiagnostics _diag;
    private readonly TimeSpan     _ttl;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private OpenApiSpec? _spec;
    private DateTime?    _lastFetch;

    public SpecValidationService(ISpecSource source, IClock clock, IDiagnostics diag, TimeSpan ttl)
    {
        _source = source;
        _clock  = clock;
        _diag   = diag;
        _ttl    = ttl;
    }

    public bool      IsLoaded   => _spec != null;
    public DateTime? LastFetch  => _lastFetch;
    public int       PathCount  => _spec?.Paths.Count ?? 0;

    /// <summary>Eagerly fetch the spec. Swallows errors.</summary>
    public async Task InitializeAsync()
    {
        try { await FetchAndLoadAsync(); }
        catch (Exception e) { _diag.Warn($"[Argos-SDK] Spec validator will retry/initialize on demand: {e.Message}"); }
    }

    public async Task<SpecValidationResult?> ValidateAsync(
        string method,
        string path,
        IDictionary<string, string>? headers = null,
        IDictionary<string, string>? query   = null,
        string? body = null)
    {
        await EnsureFreshAsync();
        if (_spec == null) return null;
        return OpenApiValidator.Validate(_spec, method, path, headers, query, body);
    }

    private async Task EnsureFreshAsync()
    {
        var stale = _spec == null
                 || _lastFetch == null
                 || _clock.UtcNow - _lastFetch.Value > _ttl;
        if (!stale) return;

        try { await FetchAndLoadAsync(); }
        catch (Exception e)
        {
            _diag.Warn($"[Argos-SDK] Background spec refresh failed: {e.Message}");
            // Push lastFetch forward so we don't hammer the gateway after a failure.
            _lastFetch = _clock.UtcNow - _ttl + TimeSpan.FromMinutes(5);
        }
    }

    private async Task FetchAndLoadAsync()
    {
        var raw = await _source.FetchAsync();
        var parsed = OpenApiSpec.Parse(raw);
        if (parsed == null) throw new Exception("fetched empty openapi spec");

        await _lock.WaitAsync();
        try
        {
            _spec = parsed;
            _lastFetch = _clock.UtcNow;
        }
        finally { _lock.Release(); }

        _diag.Info($"[Argos-SDK] OpenAPI spec loaded ({parsed.Paths.Count} paths)");
    }
}
