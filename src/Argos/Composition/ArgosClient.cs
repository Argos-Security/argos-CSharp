using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Argos.Adapters;
using Argos.Adapters.Http;
using Argos.Application;
using Argos.Application.UseCases;
using Argos.Domain.Caching;
using Argos.Domain.Resilience;
using Argos.Exceptions;
using Argos.Models;
using Argos.Ports.Outbound;

namespace Argos;

/// <summary>
/// Composition root + facade. Wires every domain piece (cache, breaker,
/// retry) and every use case behind a single, friendly surface
/// (<see cref="IArgosClient"/>) for host apps.
///
/// Most consumers should be happy with the defaults; pass a custom
/// <see cref="HttpClient"/> for advanced scenarios (DI, mocking, …)
/// or call the <see cref="ArgosClient(ArgosConfig, IArgosTransport, ISpecSource?, IClock?, IDiagnostics?)"/>
/// overload to swap any port implementation in tests.
/// </summary>
public class ArgosClient : IArgosClient
{
    private readonly IArgosTransport     _transport;
    private readonly bool                _ownsTransport;
    private readonly SpecValidationService _specSvc;

    private readonly IngestEventUseCase       _ingest;
    private readonly IngestBatchUseCase       _ingestBatch;
    private readonly CheckAccessUseCase       _checkAccess;
    private readonly BlockEntityUseCase       _block;
    private readonly GetDecisionUseCase       _getDecision;
    private readonly DetectEnvironmentUseCase _detectEnv;
    private readonly HealthCheckUseCase       _health;
    private readonly EventQueueUseCase        _queue;

    private Timer? _flushTimer;

    public ArgosConfig Config { get; }
    public SpecValidationService SpecValidator => _specSvc;

    // ─── Default ctor: most consumers ────────────────────────────────────
    public ArgosClient(ArgosConfig config, HttpClient? httpClient = null)
        : this(config, BuildHttpTransport(config, httpClient), specSource: null,
               clock: null, diagnostics: null, ownsTransport: true)
    {
    }

    // ─── DI-friendly ctor: full control over outbound ports ──────────────
    public ArgosClient(
        ArgosConfig      config,
        IArgosTransport  transport,
        ISpecSource?     specSource  = null,
        IClock?          clock       = null,
        IDiagnostics?    diagnostics = null,
        bool             ownsTransport = false)
    {
        Config         = config ?? throw new ArgumentNullException(nameof(config));
        _transport     = transport ?? throw new ArgumentNullException(nameof(transport));
        _ownsTransport = ownsTransport;

        clock       ??= SystemClock.Instance;
        diagnostics ??= TraceDiagnostics.Instance;
        specSource  ??= new HttpSpecSource(_transport);

        var breaker = new CircuitBreaker(config.CircuitBreakerThreshold, config.CircuitBreakerTimeout);
        var cache   = new BlocklistCache(config.BlocklistCacheTTL);

        _specSvc     = new SpecValidationService(specSource, clock, diagnostics, config.SpecCacheTTL);
        _ingestBatch = new IngestBatchUseCase(config, transport);
        _block       = new BlockEntityUseCase(transport);
        _ingest      = new IngestEventUseCase(config, transport, _specSvc, cache, _block, diagnostics);
        _checkAccess = new CheckAccessUseCase(transport, cache, breaker);
        _getDecision = new GetDecisionUseCase(transport);
        _detectEnv   = new DetectEnvironmentUseCase(transport, config);
        _health      = new HealthCheckUseCase(transport);
        _queue       = new EventQueueUseCase(config, _ingestBatch);

        // Fire-and-forget bootstrap. Both calls are best-effort: any failure
        // is logged via IDiagnostics and the SDK keeps running. Parity with
        // the Go reference SDK which auto-detects env_id at construction.
        _ = _specSvc.InitializeAsync();
        _ = _detectEnv.ExecuteAsync();

        if (config.FlushInterval > TimeSpan.Zero)
            _flushTimer = new Timer(_ => _ = FlushQueueAsync(), null, config.FlushInterval, config.FlushInterval);
    }

    private static IArgosTransport BuildHttpTransport(ArgosConfig config, HttpClient? http)
    {
        var breaker = new CircuitBreaker(config.CircuitBreakerThreshold, config.CircuitBreakerTimeout);
        return new HttpArgosTransport(config, breaker, http);
    }

    // ─── IArgosClient surface ────────────────────────────────────────────
    public Task InitializeAsync() => _detectEnv.ExecuteAsync();

    public Task<Event> IngestAsync(Dictionary<string, object> payload, Dictionary<string, string>? metadata = null) =>
        _ingest.ExecuteAsync(payload, metadata);

    public Task<List<Event>> IngestBatchAsync(List<Dictionary<string, object>> payloads, List<Dictionary<string, string>>? metadatas = null) =>
        _ingestBatch.ExecuteAsync(payloads, metadatas);

    public Task<Decision> GetDecisionAsync(string eventId) => _getDecision.ExecuteAsync(eventId);

    public void QueueEvent(Dictionary<string, object> payload, Dictionary<string, string>? metadata = null) =>
        _queue.Enqueue(payload, metadata);

    public Task<List<Event>> FlushQueueAsync() => _queue.FlushAsync();

    public Task<(bool Blocked, string? Reason)> IsBlockedAsync(string ip) => _checkAccess.IsIpBlockedAsync(ip);
    public Task<(bool Blocked, string? Reason)> IsUserBlockedAsync(string userId) => _checkAccess.IsUserBlockedAsync(userId);
    public Task<BlockStatus> CheckAccessAsync(string? ip = null, string? userId = null) => _checkAccess.CheckAccessAsync(ip, userId);

    public Task<List<BlocklistEntry>> GetBlocklistAsync() => _block.ListAsync();
    public Task<BlocklistEntry> BlockIpAsync(string ip, string environmentId, string? reason = null) => _block.BlockIpAsync(ip, environmentId, reason);
    public Task<BlocklistEntry> BlockUserAsync(string userId, string environmentId, string? reason = null) => _block.BlockUserAsync(userId, environmentId, reason);
    public Task UnblockAsync(string entryId) => _block.UnblockAsync(entryId);

    public Task<bool> HealthCheckAsync() => _health.ExecuteAsync();

    public void Dispose()
    {
        _flushTimer?.Dispose();
        FlushQueueAsync().GetAwaiter().GetResult();
        _queue.Dispose();
        if (_ownsTransport && _transport is IDisposable d) d.Dispose();
    }
}
