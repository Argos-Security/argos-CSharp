using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Argos.Adapters.Http;
using Argos.Application;
using Argos.Application.UseCases;
using Argos.Domain.Caching;
using Argos.Domain.Events;
using Argos.Domain.Resilience;
using Argos.Exceptions;
using Argos.Models;
using Argos.Ports.Outbound;
using Argos.Validation;
using Argos.Tests.Support;
using Xunit;

namespace Argos.Tests;

public class IngestContractTests
{
    private const string Env = "11111111-1111-1111-1111-111111111111";

    private sealed class NullSpecSource : ISpecSource
    {
        public Task<string?> FetchAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; } = new(2026, 12, 3, 10, 15, 30, DateTimeKind.Utc);
    }

    private sealed class NullDiagnostics : IDiagnostics
    {
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message) { }
    }

    private static ArgosConfig Config(int maxRetries = 0) => new()
    {
        ApiKey = "test-key",
        BaseUrl = "http://localhost:9999",
        EnvironmentId = Env,
        Timeout = TimeSpan.FromSeconds(5),
        MaxRetries = maxRetries,
        RetryJitter = false,
        RetryBaseDelay = TimeSpan.FromMilliseconds(1),
        RetryMaxDelay = TimeSpan.FromMilliseconds(5),
    };

    private static (IngestEventUseCase UseCase, StrictHttpHandler Handler) EventHarness(bool block = false)
    {
        var handler = new StrictHttpHandler { Block = block };
        var config = Config();
        var transport = new HttpArgosTransport(config, new CircuitBreaker(5, TimeSpan.FromSeconds(1)), new HttpClient(handler));
        var spec = new SpecValidationService(new NullSpecSource(), new FixedClock(), new NullDiagnostics(), TimeSpan.FromHours(1));
        var useCase = new IngestEventUseCase(
            config,
            transport,
            spec,
            new BlocklistCache(TimeSpan.FromMinutes(1)),
            new BlockEntityUseCase(transport),
            new NullDiagnostics());
        return (useCase, handler);
    }

    private static Dictionary<string, object> Flat() => new()
    {
        ["event_type"] = "login",
        ["user_id"] = "user-1",
        ["body"] = "{\"ok\":true}",
        ["query"] = "page=2&sort=asc",
    };

    private static Dictionary<string, string> Meta() => new()
    {
        ["client_ip"] = "203.0.113.7",
    };

    [Fact]
    public async Task FlatEvent_IsNormalised_AndStrictParserAcceptsIt()
    {
        var (useCase, handler) = EventHarness();

        var evt = await useCase.ExecuteAsync(Flat(), Meta());

        Assert.Equal("evt_ok", evt.Id);
        Assert.Equal("ALLOW", evt.GetVerdict());
        Assert.NotNull(handler.LastPayload);
        var payload = handler.LastPayload!.Value;

        Assert.Equal(2, payload.GetProperty("schema_version").GetInt32());
        var ev = payload.GetProperty("event");
        Assert.Equal("login", ev.GetProperty("type").GetString());
        Assert.Equal("POST", ev.GetProperty("method").GetString());
        Assert.Equal("/", ev.GetProperty("path").GetString());
        Assert.False(string.IsNullOrWhiteSpace(ev.GetProperty("timestamp").GetString()));

        var actor = payload.GetProperty("actor");
        Assert.Equal("203.0.113.7", actor.GetProperty("ip").GetString());
        Assert.Equal("user-1", actor.GetProperty("user_id").GetString());

        var data = payload.GetProperty("data");
        Assert.Equal("{\"ok\":true}", data.GetProperty("body").GetString());
        Assert.Equal("json", data.GetProperty("body_encoding").GetString());
        Assert.Equal("2", data.GetProperty("query").GetProperty("page").GetString());
    }

    [Fact]
    public async Task NestedV2Payload_IsPreserved()
    {
        var (useCase, handler) = EventHarness();
        var payload = new Dictionary<string, object>
        {
            ["schema_version"] = 2,
            ["event"] = new Dictionary<string, object>
            {
                ["type"] = "login",
                ["method"] = "GET",
                ["path"] = "/api/login",
                ["timestamp"] = "2026-12-03T10:15:30Z",
            },
            ["actor"] = new Dictionary<string, object>
            {
                ["ip"] = "198.51.100.8",
                ["user_id"] = "u-2",
            },
            ["data"] = new Dictionary<string, object>
            {
                ["query"] = new Dictionary<string, string> { ["next"] = "/home" },
                ["headers"] = new Dictionary<string, string> { ["accept"] = "*/*" },
            },
        };

        await useCase.ExecuteAsync(payload, null);

        var sent = handler.LastPayload!.Value;
        Assert.Equal("GET", sent.GetProperty("event").GetProperty("method").GetString());
        Assert.Equal("/api/login", sent.GetProperty("event").GetProperty("path").GetString());
        Assert.Equal("/home", sent.GetProperty("data").GetProperty("query").GetProperty("next").GetString());
        Assert.Equal("*/*", sent.GetProperty("data").GetProperty("headers").GetProperty("accept").GetString());
    }

    [Fact]
    public async Task MissingEventType_IsRejectedBeforeHttp()
    {
        var (useCase, handler) = EventHarness();
        var payload = new Dictionary<string, object> { ["path"] = "/x" };

        var ex = await Assert.ThrowsAsync<ArgosValidationException>(() => useCase.ExecuteAsync(payload, Meta()));

        Assert.Contains("event.type", ex.Message);
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task MissingActorIp_IsRejectedBeforeHttp()
    {
        var (useCase, handler) = EventHarness();
        var payload = new Dictionary<string, object> { ["event_type"] = "login" };

        var ex = await Assert.ThrowsAsync<ArgosValidationException>(() => useCase.ExecuteAsync(payload, null));

        Assert.Contains("actor.ip", ex.Message);
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task Block403_IsSurfacedAsABlock()
    {
        var (useCase, _) = EventHarness(block: true);

        var evt = await useCase.ExecuteAsync(Flat(), Meta());

        Assert.Equal("evt_block", evt.Id);
        Assert.Equal("BLOCK", evt.GetVerdict());
        Assert.Equal("blocked by policy", evt.Decision?.Reason);
    }

    [Fact]
    public async Task Transport_UsesApiKeyAndEnvironmentHeaders_NotAuthorization()
    {
        var (useCase, handler) = EventHarness();

        await useCase.ExecuteAsync(Flat(), Meta());

        Assert.Equal("test-key", handler.LastApiKey);
        Assert.Equal(Env, handler.LastEnvironmentId);
        Assert.Null(handler.LastAuthorization);
    }

    [Fact]
    public async Task Transport_Retries5xx_ThenOpensCircuit()
    {
        var handler = new SequenceHandler(500, 500);
        var config = Config(maxRetries: 1);
        var transport = new HttpArgosTransport(
            config,
            new CircuitBreaker(1, TimeSpan.FromSeconds(1)),
            new HttpClient(handler));

        var response = await transport.SendAsync(new TransportRequest(HttpMethod.Post, "/api/v1/ingest", new { }));

        Assert.Equal(500, response.StatusCode);
        Assert.Equal(2, handler.RequestCount);
        await Assert.ThrowsAsync<ArgosCircuitOpenException>(() =>
            transport.SendAsync(new TransportRequest(HttpMethod.Post, "/api/v1/ingest", new { })));
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Transport_DoesNotRetry4xx()
    {
        var handler = new SequenceHandler(400);
        var transport = new HttpArgosTransport(
            Config(maxRetries: 3),
            new CircuitBreaker(5, TimeSpan.FromSeconds(1)),
            new HttpClient(handler));

        var response = await transport.SendAsync(new TransportRequest(HttpMethod.Post, "/api/v1/ingest", new { }));

        Assert.Equal(400, response.StatusCode);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Transport_Reports429RetryAfter()
    {
        var handler = new SequenceHandler(429);
        var transport = new HttpArgosTransport(
            Config(),
            new CircuitBreaker(5, TimeSpan.FromSeconds(1)),
            new HttpClient(handler));

        var response = await transport.SendAsync(new TransportRequest(HttpMethod.Get, "/api/v1/events/x/decision"));

        Assert.Equal(429, response.StatusCode);
        Assert.Equal(60.0, response.RetryAfterSeconds);
    }

    [Fact]
    public async Task Batch_IsNormalisedAndValidated()
    {
        var handler = new StrictHttpHandler();
        var config = Config();
        var transport = new HttpArgosTransport(config, new CircuitBreaker(5, TimeSpan.FromSeconds(1)), new HttpClient(handler));
        var batch = new IngestBatchUseCase(config, transport);
        var payloads = new List<Dictionary<string, object>>
        {
            new() { ["event_type"] = "a", ["ip_address"] = "203.0.113.5" },
            new() { ["event_type"] = "b", ["ip_address"] = "203.0.113.5" },
        };

        var events = await batch.ExecuteAsync(payloads, null);

        Assert.Equal(2, events.Count);
        Assert.Equal("batch_0", events[0].Id);
        Assert.Equal(2, handler.LastBatch.Count);
        Assert.Equal("a", handler.LastBatch[0].GetProperty("event").GetProperty("type").GetString());
    }

    [Fact]
    public async Task Batch_InvalidEvent_IsRejectedBeforeHttp()
    {
        var handler = new StrictHttpHandler();
        var config = Config();
        var transport = new HttpArgosTransport(config, new CircuitBreaker(5, TimeSpan.FromSeconds(1)), new HttpClient(handler));
        var batch = new IngestBatchUseCase(config, transport);
        var payloads = new List<Dictionary<string, object>>
        {
            new() { ["event_type"] = "a", ["ip_address"] = "203.0.113.5" },
            new() { ["path"] = "/missing-type" },
        };

        await Assert.ThrowsAsync<ArgosValidationException>(() => batch.ExecuteAsync(payloads, null));
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task AutoBlock_OnBlockVerdict_AddsIpToBlocklist()
    {
        var adminCalled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<TransportRequest>();
        var transport = new RecordingTransport(request =>
        {
            requests.Add(request);
            if (request.Endpoint.Contains("admin/blocklist"))
            {
                adminCalled.TrySetResult(true);
                return new TransportResponse(200, "{\"id\":\"b1\",\"type\":\"ip\",\"value\":\"203.0.113.5\"}");
            }
            return new TransportResponse(403,
                "{\"verdict\":\"BLOCK\",\"event_id\":\"evt_block\",\"reason\":\"blocked by policy\"}");
        });
        var config = Config();
        config.AutoBlockOnBlock = true;
        var spec = new SpecValidationService(new NullSpecSource(), new FixedClock(), new NullDiagnostics(), TimeSpan.FromHours(1));
        var useCase = new IngestEventUseCase(
            config,
            transport,
            spec,
            new BlocklistCache(TimeSpan.FromMinutes(1)),
            new BlockEntityUseCase(transport),
            new NullDiagnostics());

        var evt = await useCase.ExecuteAsync(Flat(), Meta());
        Assert.Equal("BLOCK", evt.GetVerdict());

        await adminCalled.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Contains(requests, r => r.Endpoint == "/api/v1/admin/blocklist");
    }

    private sealed class RecordingTransport : IArgosTransport
    {
        private readonly Func<TransportRequest, TransportResponse> _responder;
        public RecordingTransport(Func<TransportRequest, TransportResponse> responder) => _responder = responder;

        public Task<TransportResponse> SendAsync(TransportRequest request, CancellationToken ct = default) =>
            Task.FromResult(_responder(request));
    }
}
