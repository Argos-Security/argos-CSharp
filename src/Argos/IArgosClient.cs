using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Argos.Models;

namespace Argos;

public interface IArgosClient : IDisposable
{
    ArgosConfig Config { get; }
    Validation.SpecValidator SpecValidator { get; }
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
