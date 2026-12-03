using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Argos;
using Argos.AspNet;
using Argos.Models;
using Moq;
using Xunit;

namespace Argos.Tests;

public class AspNetMessageHandlerTests
{
    private sealed class StubInnerHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("inner-ok"),
            });
        }
    }

    private static (Mock<IArgosClient> Client, ArgosConfig Config) Client()
    {
        var config = new ArgosConfig
        {
            ApiKey = "test-key",
            EnvironmentId = "11111111-1111-1111-1111-111111111111",
        };
        var client = new Mock<IArgosClient>();
        client.SetupGet(c => c.Config).Returns(config);
        client.Setup(c => c.CheckAccessAsync(It.IsAny<string?>(), It.IsAny<string?>()))
            .ReturnsAsync(new BlockStatus());
        return (client, config);
    }

    private static Event Allowed() => new()
    {
        Id = "evt_ok",
        Signal = "ALLOW",
        Verdict = "ALLOW",
        Decision = new Decision { Verdict = "ALLOW", Reason = "ok" },
    };

    private static Event Blocked() => new()
    {
        Id = "evt_block",
        Signal = "BLOCK",
        Verdict = "BLOCK",
        Decision = new Decision { Verdict = "BLOCK", Reason = "bad payload" },
    };

    private static HttpRequestMessage Request(string path = "/api/todos", string body = "")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "http://example.test" + path);
        if (body.Length > 0)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return request;
    }

    [Fact]
    public async Task BlockedRequest_Returns403WithoutCallingInnerHandler()
    {
        var (client, _) = Client();
        client.Setup(c => c.CheckAccessAsync("127.0.0.1", "anonymous"))
            .ReturnsAsync(new BlockStatus { Blocked = true, BlockReason = "known bot" });
        var inner = new StubInnerHandler();
        var handler = new ArgosMessageHandler(client.Object) { InnerHandler = inner };

        using var invoker = new HttpMessageInvoker(handler);
        var response = await invoker.SendAsync(Request(), CancellationToken.None);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("BLOCK", response.Headers.GetValues("X-Argos-Verdict").First());
        Assert.Equal(0, inner.Calls);
    }

    [Fact]
    public async Task AsyncMode_QueuesAndCallsInnerHandler()
    {
        var (client, _) = Client();
        Dictionary<string, object>? queued = null;
        client.Setup(c => c.QueueEvent(It.IsAny<Dictionary<string, object>>(), It.IsAny<Dictionary<string, string>?>()))
            .Callback<Dictionary<string, object>, Dictionary<string, string>?>((p, _) => queued = p);
        var inner = new StubInnerHandler();
        var handler = new ArgosMessageHandler(client.Object) { InnerHandler = inner };

        using var invoker = new HttpMessageInvoker(handler);
        var response = await invoker.SendAsync(Request(), CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("allow", Assert.Single(response.Headers.GetValues("X-Argos-Verdict")));
        Assert.Equal(1, inner.Calls);
        Assert.NotNull(queued);
    }

    [Fact]
    public async Task SyncBlock_Returns403WithoutCallingInnerHandler()
    {
        var (client, _) = Client();
        client.Setup(c => c.IngestAsync(It.IsAny<Dictionary<string, object>>(), It.IsAny<Dictionary<string, string>?>()))
            .ReturnsAsync(Blocked());
        var inner = new StubInnerHandler();
        var handler = new ArgosMessageHandler(client.Object, new ArgosMessageHandlerConfig { Mode = "sync" })
        {
            InnerHandler = inner,
        };

        using var invoker = new HttpMessageInvoker(handler);
        var response = await invoker.SendAsync(Request(), CancellationToken.None);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, inner.Calls);
    }

    [Fact]
    public async Task SyncAllow_SetsHeadersAndCallsInnerHandler()
    {
        var (client, _) = Client();
        client.Setup(c => c.IngestAsync(It.IsAny<Dictionary<string, object>>(), It.IsAny<Dictionary<string, string>?>()))
            .ReturnsAsync(Allowed());
        var inner = new StubInnerHandler();
        var handler = new ArgosMessageHandler(client.Object, new ArgosMessageHandlerConfig { Mode = "sync" })
        {
            InnerHandler = inner,
        };

        using var invoker = new HttpMessageInvoker(handler);
        var response = await invoker.SendAsync(Request(), CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ALLOW", Assert.Single(response.Headers.GetValues("X-Argos-Verdict")));
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task ExcludedPath_SkipsArgos()
    {
        var (client, _) = Client();
        var inner = new StubInnerHandler();
        var handler = new ArgosMessageHandler(client.Object, new ArgosMessageHandlerConfig
        {
            ExcludePaths = new List<string> { "/health" },
        })
        { InnerHandler = inner };

        using var invoker = new HttpMessageInvoker(handler);
        var response = await invoker.SendAsync(Request("/health"), CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, inner.Calls);
        client.Verify(c => c.CheckAccessAsync(It.IsAny<string?>(), It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task IncludeBody_CapturesRequestBodyForAsyncQueue()
    {
        var (client, _) = Client();
        Dictionary<string, object>? queued = null;
        client.Setup(c => c.QueueEvent(It.IsAny<Dictionary<string, object>>(), It.IsAny<Dictionary<string, string>?>()))
            .Callback<Dictionary<string, object>, Dictionary<string, string>?>((p, _) => queued = p);
        var handler = new ArgosMessageHandler(client.Object, new ArgosMessageHandlerConfig
        {
            Mode = "async",
            IncludeBody = true,
        })
        { InnerHandler = new StubInnerHandler() };

        using var invoker = new HttpMessageInvoker(handler);
        await invoker.SendAsync(Request(body: "{\"text\":\"hello\"}"), CancellationToken.None);

        var data = (Dictionary<string, object>)queued!["data"];
        Assert.Equal("{\"text\":\"hello\"}", data["body"]);
    }
}
