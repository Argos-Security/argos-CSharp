using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Argos;
using Argos.AspNetCore;
using Argos.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Argos.Tests;

public class AspNetCoreMiddlewareTests
{
    private static (DefaultHttpContext Context, MemoryStream Body) Context(
        string path = "/api/todos",
        string method = "POST",
        string body = "",
        string? remoteIp = "203.0.113.10")
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = method;
        ctx.Request.Path = path;
        ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        ctx.Request.ContentLength = body.Length;
        if (remoteIp != null)
            ctx.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
        var responseBody = new MemoryStream();
        ctx.Response.Body = responseBody;
        return (ctx, responseBody);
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

    private static Event Allowed(string reason = "ok") => new()
    {
        Id = "evt_ok",
        EventId = "evt_ok",
        Signal = "ALLOW",
        Verdict = "ALLOW",
        Reason = reason,
        Decision = new Decision { Verdict = "ALLOW", Reason = reason },
    };

    private static Event Blocked(string reason = "bad payload") => new()
    {
        Id = "evt_block",
        EventId = "evt_block",
        Signal = "BLOCK",
        Verdict = "BLOCK",
        Reason = reason,
        Decision = new Decision { Verdict = "BLOCK", Reason = reason },
    };

    private static string ReadBody(Stream stream)
    {
        stream.Position = 0;
        return new StreamReader(stream).ReadToEnd();
    }

    [Fact]
    public async Task ExcludedPath_PassesThroughWithoutArgos()
    {
        var (client, _) = Client();
        var (ctx, _) = Context(path: "/health/live");
        var next = false;
        var middleware = new ArgosMiddleware(_ => { next = true; return Task.CompletedTask; },
            client.Object, new ArgosMiddlewareConfig { ExcludePaths = new List<string> { "/health" } });

        await middleware.InvokeAsync(ctx);

        Assert.True(next);
        client.Verify(c => c.CheckAccessAsync(It.IsAny<string?>(), It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task BlocklistHit_Returns403AndDoesNotCallNext()
    {
        var (client, _) = Client();
        client.Setup(c => c.CheckAccessAsync("203.0.113.10", "anonymous"))
            .ReturnsAsync(new BlockStatus { Blocked = true, BlockReason = "known bot" });
        var (ctx, body) = Context();
        var next = false;
        var middleware = new ArgosMiddleware(_ => { next = true; return Task.CompletedTask; },
            client.Object, new ArgosMiddlewareConfig());

        await middleware.InvokeAsync(ctx);

        Assert.False(next);
        Assert.Equal(403, ctx.Response.StatusCode);
        Assert.Equal("BLOCK", ctx.Response.Headers["X-Argos-Verdict"].ToString());
        Assert.Contains("known bot", ReadBody(body));
    }

    [Fact]
    public async Task AsyncMode_QueuesEventAndAllows()
    {
        var (client, _) = Client();
        Dictionary<string, object>? queued = null;
        client.Setup(c => c.QueueEvent(It.IsAny<Dictionary<string, object>>(), It.IsAny<Dictionary<string, string>?>()))
            .Callback<Dictionary<string, object>, Dictionary<string, string>?>((p, _) => queued = p);
        var (ctx, _) = Context(method: "GET", body: "");
        var next = false;
        var middleware = new ArgosMiddleware(_ => { next = true; return Task.CompletedTask; },
            client.Object, new ArgosMiddlewareConfig { Mode = "async", IncludeBody = false });

        await middleware.InvokeAsync(ctx);

        Assert.True(next);
        Assert.Equal("allow", ctx.Response.Headers["X-Argos-Verdict"].ToString());
        Assert.NotNull(queued);
        Assert.Equal("http_request", ((Dictionary<string, object>)queued!["event"])["type"]);
        Assert.Equal("GET", ((Dictionary<string, object>)queued!["event"])["method"]);
    }

    [Fact]
    public async Task SyncAllow_SetsVerdictHeaderAndContinues()
    {
        var (client, _) = Client();
        client.Setup(c => c.IngestAsync(It.IsAny<Dictionary<string, object>>(), It.IsAny<Dictionary<string, string>?>()))
            .ReturnsAsync(Allowed("fine"));
        var (ctx, _) = Context();
        var next = false;
        var middleware = new ArgosMiddleware(_ => { next = true; return Task.CompletedTask; },
            client.Object, new ArgosMiddlewareConfig { Mode = "sync", IncludeBody = false });

        await middleware.InvokeAsync(ctx);

        Assert.True(next);
        Assert.Equal("ALLOW", ctx.Response.Headers["X-Argos-Verdict"].ToString());
        Assert.Equal("fine", ctx.Response.Headers["X-Argos-Reason"].ToString());
    }

    [Fact]
    public async Task SyncBlock_Returns403AndDoesNotCallNext()
    {
        var (client, _) = Client();
        client.Setup(c => c.IngestAsync(It.IsAny<Dictionary<string, object>>(), It.IsAny<Dictionary<string, string>?>()))
            .ReturnsAsync(Blocked());
        var (ctx, body) = Context();
        var next = false;
        var middleware = new ArgosMiddleware(_ => { next = true; return Task.CompletedTask; },
            client.Object, new ArgosMiddlewareConfig { Mode = "sync", IncludeBody = false });

        await middleware.InvokeAsync(ctx);

        Assert.False(next);
        Assert.Equal(403, ctx.Response.StatusCode);
        Assert.Contains("bad payload", ReadBody(body));
    }

    [Fact]
    public async Task IngestFailure_FailsOpen()
    {
        var (client, _) = Client();
        client.Setup(c => c.IngestAsync(It.IsAny<Dictionary<string, object>>(), It.IsAny<Dictionary<string, string>?>()))
            .ThrowsAsync(new InvalidOperationException("gateway down"));
        var (ctx, _) = Context();
        var next = false;
        var middleware = new ArgosMiddleware(_ => { next = true; return Task.CompletedTask; },
            client.Object, new ArgosMiddlewareConfig { Mode = "sync", IncludeBody = false });

        await middleware.InvokeAsync(ctx);

        Assert.True(next);
        Assert.Equal("gateway down", ctx.Response.Headers["X-Argos-Error"].ToString());
    }

    [Fact]
    public async Task BodyIsCapturedWhenEnabled()
    {
        var (client, _) = Client();
        Dictionary<string, object>? queued = null;
        client.Setup(c => c.QueueEvent(It.IsAny<Dictionary<string, object>>(), It.IsAny<Dictionary<string, string>?>()))
            .Callback<Dictionary<string, object>, Dictionary<string, string>?>((p, _) => queued = p);
        var (ctx, _) = Context(body: "{\"text\":\"hello\"}");
        var middleware = new ArgosMiddleware(_ => Task.CompletedTask,
            client.Object, new ArgosMiddlewareConfig { Mode = "async", IncludeBody = true });

        await middleware.InvokeAsync(ctx);

        var data = (Dictionary<string, object>)queued!["data"];
        Assert.Equal("{\"text\":\"hello\"}", data["body"]);
    }

    [Fact]
    public async Task TrustedProxy_StripsTrustedHopFromForwardedFor()
    {
        var (client, config) = Client();
        config.TrustedProxies = new[] { "10.1.2.3" };
        var (ctx, _) = Context(remoteIp: "10.1.2.3");
        ctx.Request.Headers["X-Forwarded-For"] = "198.51.100.7, 10.1.2.3";
        var middleware = new ArgosMiddleware(_ => Task.CompletedTask,
            client.Object, new ArgosMiddlewareConfig { Mode = "async", IncludeBody = false });

        await middleware.InvokeAsync(ctx);

        client.Verify(c => c.CheckAccessAsync("198.51.100.7", "anonymous"), Times.Once);
    }

    [Fact]
    public void AddArgos_RegistersResolvableClient()
    {
        var services = new ServiceCollection();
        services.AddArgos(o =>
        {
            o.ApiKey = "test-key";
            o.BaseUrl = "http://127.0.0.1:9";
            o.EnvironmentId = "11111111-1111-1111-1111-111111111111";
        });
        using var provider = services.BuildServiceProvider();

        var client = provider.GetRequiredService<IArgosClient>();

        Assert.IsType<ArgosClient>(client);
        Assert.Equal("test-key", client.Config.ApiKey);
        client.Dispose();
    }

    [Fact]
    public void AddArgos_RequiresApiKey()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentException>(() => services.AddArgos(_ => { }));
    }
}
