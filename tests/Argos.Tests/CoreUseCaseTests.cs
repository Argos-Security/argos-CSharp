using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Argos.Application.UseCases;
using Argos.Domain.Caching;
using Argos.Domain.Events;
using Argos.Domain.Resilience;
using Argos.Exceptions;
using Argos.Models;
using Argos.Ports.Outbound;
using Xunit;

namespace Argos.Tests;

public class CoreUseCaseTests
{
    private const string Env = "11111111-1111-1111-1111-111111111111";

    private sealed class FakeTransport : IArgosTransport
    {
        public List<TransportRequest> Requests { get; } = new();
        public Func<TransportRequest, TransportResponse> Responder { get; set; } =
            _ => new TransportResponse(200, "{}");

        public Task<TransportResponse> SendAsync(TransportRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            return Task.FromResult(Responder(request));
        }
    }

    private static ArgosConfig Config() => new()
    {
        ApiKey = "test-key",
        BaseUrl = "http://localhost:9999",
        EnvironmentId = Env,
    };

    [Fact]
    public async Task CheckAccess_CachesResultAndAvoidsSecondRequest()
    {
        var transport = new FakeTransport
        {
            Responder = _ => new TransportResponse(200, "{\"blocked\":true,\"reason\":\"bad\"}"),
        };
        var useCase = new CheckAccessUseCase(
            transport,
            new BlocklistCache(TimeSpan.FromMinutes(1)),
            new CircuitBreaker(5, TimeSpan.FromSeconds(1)));

        var first = await useCase.IsIpBlockedAsync("203.0.113.7");
        var second = await useCase.IsIpBlockedAsync("203.0.113.7");

        Assert.True(first.Blocked);
        Assert.Equal("bad", second.Reason);
        Assert.Single(transport.Requests);
        Assert.Equal("/api/v1/admin/blocklist/ip/check?ip=203.0.113.7", transport.Requests[0].Endpoint);
    }

    [Fact]
    public async Task CheckAccess_OpenCircuitFailsOpenWithoutTransport()
    {
        var breaker = new CircuitBreaker(1, TimeSpan.FromSeconds(1));
        breaker.RecordFailure();
        var transport = new FakeTransport();
        var useCase = new CheckAccessUseCase(transport, new BlocklistCache(TimeSpan.FromMinutes(1)), breaker);

        var result = await useCase.IsIpBlockedAsync("203.0.113.7");

        Assert.False(result.Blocked);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task CheckAccess_CombinesIpAndUserReasons()
    {
        var transport = new FakeTransport
        {
            Responder = request => request.Endpoint.Contains("/ip/")
                ? new TransportResponse(200, "{\"blocked\":true,\"reason\":\"ip bad\"}")
                : new TransportResponse(200, "{\"blocked\":true,\"reason\":\"user bad\"}"),
        };
        var useCase = new CheckAccessUseCase(
            transport,
            new BlocklistCache(TimeSpan.FromMinutes(1)),
            new CircuitBreaker(5, TimeSpan.FromSeconds(1)));

        var status = await useCase.CheckAccessAsync("203.0.113.7", "u1");

        Assert.True(status.Blocked);
        Assert.True(status.IpBlocked);
        Assert.True(status.UserBlocked);
        Assert.Contains("ip bad", status.BlockReason);
        Assert.Contains("user bad", status.BlockReason);
    }

    [Fact]
    public async Task BlockEntity_UsesDocumentedEndpoints()
    {
        var transport = new FakeTransport
        {
            Responder = request => request.Method == HttpMethod.Delete
                ? new TransportResponse(204, "")
                : request.Endpoint.EndsWith("/admin/blocklist") && request.Method == HttpMethod.Get
                    ? new TransportResponse(200, "[{\"id\":\"b1\",\"type\":\"ip\",\"value\":\"203.0.113.1\"}]")
                    : new TransportResponse(200, "{\"id\":\"b1\",\"type\":\"ip\",\"value\":\"203.0.113.1\"}"),
        };
        var useCase = new BlockEntityUseCase(transport);

        var entry = await useCase.BlockIpAsync("203.0.113.1", Env, "spam");
        var list = await useCase.ListAsync();
        await useCase.UnblockAsync("b1");

        Assert.Equal("b1", entry.Id);
        Assert.Single(list);
        Assert.Equal(HttpMethod.Delete, transport.Requests[^1].Method);
        Assert.Equal("/api/v1/admin/blocklist/b1", transport.Requests[^1].Endpoint);
    }

    [Fact]
    public async Task EventQueue_BoundsSizeAndFlushesNormalisedBatch()
    {
        var config = Config();
        config.QueueSize = 2;
        var transport = new FakeTransport
        {
            Responder = _ => new TransportResponse(200, "{\"event_ids\":[\"e1\",\"e2\"]}"),
        };
        var batch = new IngestBatchUseCase(config, transport);
        var queue = new EventQueueUseCase(config, batch);

        queue.Enqueue(new Dictionary<string, object> { ["event_type"] = "first", ["ip_address"] = "203.0.113.1" }, null);
        queue.Enqueue(new Dictionary<string, object> { ["event_type"] = "second", ["ip_address"] = "203.0.113.1" }, null);
        queue.Enqueue(new Dictionary<string, object> { ["event_type"] = "third", ["ip_address"] = "203.0.113.1" }, null);

        var events = await queue.FlushAsync();

        Assert.Equal(2, events.Count);
        Assert.Single(transport.Requests);
        var body = JsonSerializer.Serialize(transport.Requests[0].Body);
        Assert.Contains("\"second\"", body);
        Assert.Contains("\"third\"", body);
        Assert.DoesNotContain("\"first\"", body);
    }

    [Fact]
    public async Task GetDecision_HealthAndDetectEnvironment()
    {
        var transport = new FakeTransport
        {
            Responder = request => request.Endpoint switch
            {
                "/api/v1/events/e1/decision" => new TransportResponse(200, "{\"verdict\":\"BLOCK\",\"reason\":\"bot\"}"),
                "/health" => new TransportResponse(200, "{\"status\":\"ok\"}"),
                "/api/v1/me" => new TransportResponse(200, $"{{\"environment_id\":\"{Env}\"}}"),
                _ => new TransportResponse(404, "{}"),
            },
        };
        var config = Config();
        config.EnvironmentId = "";

        var decision = await new GetDecisionUseCase(transport).ExecuteAsync("e1");
        Assert.True(decision.Verdict == "BLOCK"); // Decision is a plain model here, no normalization.

        Assert.True(await new HealthCheckUseCase(transport).ExecuteAsync());
        await new DetectEnvironmentUseCase(transport, config).ExecuteAsync();
        Assert.Equal(Env, config.EnvironmentId);
    }

    [Fact]
    public void EventNormalizer_DefaultsAndRejectsMissingFields()
    {
        var payload = EventNormalizer.NormalizePayload(
            new Dictionary<string, object>
            {
                ["event_type"] = "login",
                ["query"] = "a=1&b=two",
            },
            new Dictionary<string, string> { ["client_ip"] = "203.0.113.9" });

        var evt = (Dictionary<string, object>)payload["event"];
        Assert.Equal("POST", evt["method"]);
        Assert.Equal("/", evt["path"]);
        var data = (Dictionary<string, object>)payload["data"];
        var query = (Dictionary<string, object>)data["query"];
        Assert.Equal("1", query["a"]);
        Assert.Equal("two", query["b"]);

        var missingType = Assert.Throws<ArgosValidationException>(() =>
            EventNormalizer.NormalizePayload(new Dictionary<string, object> { ["path"] = "/x" }, null));
        Assert.Contains("event.type", missingType.Message);

        var missingIp = Assert.Throws<ArgosValidationException>(() =>
            EventNormalizer.NormalizePayload(new Dictionary<string, object> { ["event_type"] = "login" }, null));
        Assert.Contains("actor.ip", missingIp.Message);
    }
}
