using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Argos.Models;

namespace Argos.Application.UseCases;

/// <summary>
/// Lock-free ring-buffer-style queue for fire-and-forget ingestion.
/// Owns the queue lifecycle (background flushing) and delegates the
/// actual HTTP work to <see cref="IngestBatchUseCase"/>.
/// </summary>
public class EventQueueUseCase
{
    private readonly ArgosConfig         _config;
    private readonly IngestBatchUseCase  _batch;
    private readonly ConcurrentQueue<(Dictionary<string, object> Payload, Dictionary<string, string> Metadata)> _queue = new();
    private readonly SemaphoreSlim       _flushLock = new(1, 1);

    public EventQueueUseCase(ArgosConfig config, IngestBatchUseCase batch)
    {
        _config = config;
        _batch  = batch;
    }

    public void Enqueue(Dictionary<string, object> payload, Dictionary<string, string>? metadata)
    {
        if (_queue.Count >= _config.QueueSize) _queue.TryDequeue(out _);
        _queue.Enqueue((payload, metadata ?? new Dictionary<string, string>()));
    }

    public async Task<List<Event>> FlushAsync()
    {
        if (_queue.IsEmpty) return new List<Event>();
        if (!await _flushLock.WaitAsync(0)) return new List<Event>();

        try
        {
            var payloads  = new List<Dictionary<string, object>>();
            var metadatas = new List<Dictionary<string, string>>();

            while (_queue.TryDequeue(out var item))
            {
                payloads.Add(item.Payload);
                metadatas.Add(item.Metadata);
            }

            if (payloads.Count == 0) return new List<Event>();
            return await _batch.ExecuteAsync(payloads, metadatas);
        }
        catch { return new List<Event>(); }
        finally { _flushLock.Release(); }
    }

    public void Dispose() => _flushLock.Dispose();
}
