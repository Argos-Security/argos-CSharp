using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Argos.Application;
using Argos.Models;

namespace Argos;

/// <summary>
/// Inbound port: the facade host apps and framework adapters call into.
/// Implemented by <c>Argos.ArgosClient</c> in the composition root.
/// </summary>
public interface IArgosClient : IDisposable
{
    ArgosConfig Config { get; }
    SpecValidationService SpecValidator { get; }

    Task InitializeAsync();
    Task<Event> IngestAsync(Dictionary<string, object> payload, Dictionary<string, string>? metadata = null);
    Task<List<Event>> IngestBatchAsync(List<Dictionary<string, object>> payloads, List<Dictionary<string, string>>? metadatas = null);
    Task<Decision> GetDecisionAsync(string eventId);

    void QueueEvent(Dictionary<string, object> payload, Dictionary<string, string>? metadata = null);
    Task<List<Event>> FlushQueueAsync();

    Task<(bool Blocked, string? Reason)> IsBlockedAsync(string ip);
    Task<(bool Blocked, string? Reason)> IsUserBlockedAsync(string userId);
    Task<BlockStatus> CheckAccessAsync(string? ip = null, string? userId = null);

    Task<List<BlocklistEntry>> GetBlocklistAsync();
    Task<BlocklistEntry> BlockIpAsync(string ip, string environmentId, string? reason = null);
    Task<BlocklistEntry> BlockUserAsync(string userId, string environmentId, string? reason = null);
    Task UnblockAsync(string entryId);

    Task<bool> HealthCheckAsync();
}
