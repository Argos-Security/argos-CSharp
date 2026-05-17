using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Argos.Validation;
using Xunit;

namespace Argos.Tests;

internal class StubHandler : HttpMessageHandler
{
    public int CallCount { get; private set; }
    public Func<HttpRequestMessage, HttpResponseMessage>? Responder { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;
        return Task.FromResult(Responder?.Invoke(request)
            ?? new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

public class SpecValidatorTests
{
    private static readonly object MiniSpec = new
    {
        openapi = "3.0.0",
        paths = new Dictionary<string, object>
        {
            ["/api/todos"] = new Dictionary<string, object>
            {
                ["get"] = new { summary = "list" },
                ["post"] = new
                {
                    summary = "create",
                    requestBody = new
                    {
                        content = new Dictionary<string, object>
                        {
                            ["application/json"] = new { schema = new { } },
                        },
                    },
                },
            },
            ["/api/todos/{id}"] = new Dictionary<string, object>
            {
                ["patch"] = new { summary = "update" },
                ["delete"] = new { summary = "destroy" },
            },
        },
    };

    private static (SpecValidator, StubHandler) Make(object? spec = null, HttpStatusCode status = HttpStatusCode.OK)
    {
        var handler = new StubHandler
        {
            Responder = _ =>
            {
                if (status != HttpStatusCode.OK)
                    return new HttpResponseMessage(status);
                var payload = JsonSerializer.Serialize(new { spec = JsonSerializer.Serialize(spec ?? MiniSpec) });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json"),
                };
            },
        };
        var http = new HttpClient(handler);
        var v = new SpecValidator("http://argos.test", "key", http);
        return (v, handler);
    }

    [Fact]
    public async Task Initialize_LoadsSpec()
    {
        var (v, _) = Make();
        await v.InitializeAsync();
        Assert.True(v.IsLoaded);
        Assert.Equal(2, v.PathCount);
    }

    [Fact]
    public async Task Initialize_SwallowsErrors()
    {
        var (v, _) = Make(status: HttpStatusCode.InternalServerError);
        await v.InitializeAsync();
        Assert.False(v.IsLoaded);
    }

    [Fact]
    public async Task Validate_ReturnsNullWhenSpecNotLoaded()
    {
        var (v, _) = Make(status: HttpStatusCode.InternalServerError);
        var result = await v.ValidateAsync("GET", "/api/todos");
        Assert.Null(result);
    }

    [Fact]
    public async Task Validate_HappyPath()
    {
        var (v, _) = Make();
        await v.InitializeAsync();
        var result = await v.ValidateAsync("GET", "/api/todos");
        Assert.NotNull(result);
        Assert.True(result!.Valid);
        Assert.True(result.RouteMatched);
        Assert.Equal("/api/todos", result.MatchedPath);
        Assert.Empty(result.Violations);
    }

    [Fact]
    public async Task Validate_PathWithParam()
    {
        var (v, _) = Make();
        await v.InitializeAsync();
        var result = await v.ValidateAsync("PATCH", "/api/todos/42");
        Assert.True(result!.Valid);
        Assert.Equal("/api/todos/{id}", result.MatchedPath);
    }

    [Fact]
    public async Task Validate_UnknownRoute_Severity80()
    {
        var (v, _) = Make();
        await v.InitializeAsync();
        var result = await v.ValidateAsync("GET", "/no/such/route");
        Assert.False(result!.Valid);
        Assert.False(result.RouteMatched);
        var violation = Assert.Single(result.Violations);
        Assert.Equal("UNKNOWN_ROUTE", violation.Type);
        Assert.Equal(80, violation.Severity);
    }

    [Fact]
    public async Task Validate_MethodNotAllowed_ReportsUnknownRoute()
    {
        var (v, _) = Make();
        await v.InitializeAsync();
        var result = await v.ValidateAsync("PUT", "/api/todos");
        Assert.False(result!.Valid);
        Assert.True(result.RouteMatched);
        var violation = Assert.Single(result.Violations);
        Assert.Equal("UNKNOWN_ROUTE", violation.Type);
        Assert.Contains("PUT", violation.Message);
    }

    [Fact]
    public async Task Validate_MalformedBody_Severity50()
    {
        var (v, _) = Make();
        await v.InitializeAsync();
        var result = await v.ValidateAsync("POST", "/api/todos", body: "this is not json");
        Assert.False(result!.Valid);
        Assert.True(result.RouteMatched);
        var violation = Assert.Single(result.Violations);
        Assert.Equal("INVALID_BODY", violation.Type);
        Assert.Equal(50, violation.Severity);
    }

    [Fact]
    public async Task Validate_RefreshesAfterTtl()
    {
        var (v, handler) = Make();
        var v2 = new SpecValidator("http://argos.test", "key", new HttpClient(handler), TimeSpan.FromMilliseconds(30));
        await v2.InitializeAsync();
        Assert.Equal(1, handler.CallCount);

        await v2.ValidateAsync("GET", "/api/todos");
        Assert.Equal(1, handler.CallCount);

        await Task.Delay(60);
        await v2.ValidateAsync("GET", "/api/todos");
        Assert.Equal(2, handler.CallCount);
    }
}
