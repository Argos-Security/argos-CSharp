using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Argos.Domain.Events;
using Argos.Models;
using Argos.Ports.Outbound;
using Argos.Validation;

namespace Argos.Application.UseCases;

public class IngestBatchUseCase
{
    private readonly ArgosConfig _config;
    private readonly IArgosTransport _transport;

    public IngestBatchUseCase(ArgosConfig config, IArgosTransport transport)
    {
        _config = config;
        _transport = transport;
    }

    public async Task<List<Event>> ExecuteAsync(
        List<Dictionary<string, object>> payloads,
        List<Dictionary<string, string>>? metadatas)
    {
        var normalizedPayloads = new List<Dictionary<string, object>>();
        var packets = payloads.Select((p, i) =>
        {
            var m = EventNormalizer.NormalizePayload(
                p,
                metadatas != null && i < metadatas.Count ? metadatas[i] : null);
            var meta = EventNormalizer.Normalize(
                m,
                metadatas != null && i < metadatas.Count ? metadatas[i] : null,
                _config.EnvironmentId);
            MetadataValidator.Validate(meta);
            normalizedPayloads.Add(m);
            return new { payload = m, metadata = meta };
        }).ToList();

        var res = await _transport.SendAsync(new TransportRequest(
            HttpMethod.Post,
            "/api/v1/ingest/batch",
            new { events = packets }));

        var element = ResponseInterpreter.Interpret<JsonElement>(res);
        var result = new List<Event>();

        if (element.TryGetProperty("event_ids", out var eventIds) &&
            eventIds.ValueKind == JsonValueKind.Array)
        {
            for (int i = 0; i < eventIds.GetArrayLength(); i++)
            {
                var id = eventIds[i].GetString() ?? "";
                result.Add(new Event
                {
                    Id = id,
                    EventId = id,
                    Signal = "ACCEPTED",
                    Payload = i < normalizedPayloads.Count ? normalizedPayloads[i] : payloads[i],
                });
            }
        }
        return result;
    }
}
