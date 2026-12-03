using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Argos.Application;
using Argos.Ports.Outbound;
using Argos.Validation;
using Xunit;

namespace Argos.Tests;

/// <summary>
/// Tests target <see cref="SpecValidationService"/> directly through its
/// outbound ports (<see cref="ISpecSource"/> + <see cref="IClock"/>) —
/// no HTTP, no real time, no shared <c>HttpClient</c>.
/// </summary>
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

    // ─── Stub ports ──────────────────────────────────────────────────────
    private class StubSpecSource : ISpecSource
    {
        public int CallCount { get; private set; }
        public Func<string?>? Responder { get; set; }
        public Task<string?> FetchAsync(CancellationToken ct = default)
        {
            CallCount++;
            return Task.FromResult(Responder?.Invoke());
        }
    }

    private class StubClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    }

    private class NullDiagnostics : IDiagnostics
    {
        public void Info(string m) { }
        public void Warn(string m) { }
        public void Error(string m) { }
    }

    private static (SpecValidationService Svc, StubSpecSource Src, StubClock Clock) Make(
        bool returnSpec = true,
        TimeSpan? ttl = null)
    {
        var src = new StubSpecSource
        {
            Responder = () => returnSpec ? JsonSerializer.Serialize(MiniSpec) : null,
        };
        return MakeFrom(src, ttl);
    }

    private static (SpecValidationService Svc, StubSpecSource Src, StubClock Clock) MakeFrom(
        StubSpecSource src,
        TimeSpan? ttl = null)
    {
        var clock = new StubClock();
        var diag = new NullDiagnostics();
        var svc = new SpecValidationService(src, clock, diag, ttl ?? TimeSpan.FromHours(1));
        return (svc, src, clock);
    }

    [Fact]
    public async Task Initialize_LoadsSpec()
    {
        var (svc, _, _) = Make();
        await svc.InitializeAsync();
        Assert.True(svc.IsLoaded);
        Assert.Equal(2, svc.PathCount);
    }

    [Fact]
    public async Task Initialize_SwallowsErrors()
    {
        var (svc, _, _) = Make(returnSpec: false);
        await svc.InitializeAsync();
        Assert.False(svc.IsLoaded);
    }

    [Fact]
    public async Task Validate_ReturnsNullWhenSpecNotLoaded()
    {
        var (svc, _, _) = Make(returnSpec: false);
        var result = await svc.ValidateAsync("GET", "/api/todos");
        Assert.Null(result);
    }

    [Fact]
    public async Task Validate_HappyPath()
    {
        var (svc, _, _) = Make();
        await svc.InitializeAsync();
        var result = await svc.ValidateAsync("GET", "/api/todos");
        Assert.NotNull(result);
        Assert.True(result!.Valid);
        Assert.True(result.RouteMatched);
        Assert.Equal("/api/todos", result.MatchedPath);
        Assert.Empty(result.Violations);
    }

    [Fact]
    public async Task Validate_PathWithParam()
    {
        var (svc, _, _) = Make();
        await svc.InitializeAsync();
        var result = await svc.ValidateAsync("PATCH", "/api/todos/42");
        Assert.True(result!.Valid);
        Assert.Equal("/api/todos/{id}", result.MatchedPath);
    }

    [Fact]
    public async Task Validate_UnknownRoute_Severity80()
    {
        var (svc, _, _) = Make();
        await svc.InitializeAsync();
        var result = await svc.ValidateAsync("GET", "/no/such/route");
        Assert.False(result!.Valid);
        Assert.False(result.RouteMatched);
        var v = Assert.Single(result.Violations);
        Assert.Equal("UNKNOWN_ROUTE", v.Type);
        Assert.Equal(80, v.Severity);
    }

    [Fact]
    public async Task Validate_MethodNotAllowed_ReportsUnknownRoute()
    {
        var (svc, _, _) = Make();
        await svc.InitializeAsync();
        var result = await svc.ValidateAsync("PUT", "/api/todos");
        Assert.False(result!.Valid);
        Assert.True(result.RouteMatched);
        var v = Assert.Single(result.Violations);
        Assert.Equal("UNKNOWN_ROUTE", v.Type);
        Assert.Contains("PUT", v.Message);
    }

    [Fact]
    public async Task Validate_MalformedBody_Severity50()
    {
        var (svc, _, _) = Make();
        await svc.InitializeAsync();
        var result = await svc.ValidateAsync("POST", "/api/todos", body: "this is not json");
        Assert.False(result!.Valid);
        Assert.True(result.RouteMatched);
        var v = Assert.Single(result.Violations);
        Assert.Equal("INVALID_BODY", v.Type);
        Assert.Equal(50, v.Severity);
    }

    [Fact]
    public async Task Validate_RefreshesAfterTtl()
    {
        var (svc, src, clock) = Make(ttl: TimeSpan.FromMinutes(30));
        await svc.InitializeAsync();
        Assert.Equal(1, src.CallCount);

        await svc.ValidateAsync("GET", "/api/todos");
        Assert.Equal(1, src.CallCount); // still cached

        clock.UtcNow = clock.UtcNow.AddHours(1); // jump past TTL
        await svc.ValidateAsync("GET", "/api/todos");
        Assert.Equal(2, src.CallCount); // refreshed
    }

    private static object ParameterSpec() => new
    {
        openapi = "3.0.0",
        paths = new Dictionary<string, object>
        {
            ["/api/todos"] = new Dictionary<string, object>
            {
                ["get"] = new
                {
                    parameters = new object[]
                    {
                        new
                        {
                            name = "limit",
                            @in = "query",
                            required = true,
                            schema = new { type = "integer" },
                        },
                        new
                        {
                            name = "X-Tenant",
                            @in = "header",
                            required = false,
                            schema = new { type = "string" },
                        },
                    },
                },
            },
            ["/api/todos/{id}"] = new Dictionary<string, object>
            {
                ["get"] = new
                {
                    parameters = new object[]
                    {
                        new
                        {
                            name = "id",
                            @in = "path",
                            required = true,
                            schema = new { type = "integer" },
                        },
                    },
                },
            },
        },
    };

    private static (SpecValidationService Svc, StubSpecSource Src) MakeParams()
    {
        var src = new StubSpecSource { Responder = () => JsonSerializer.Serialize(ParameterSpec()) };
        var (svc, _, _) = MakeFrom(src);
        return (svc, src);
    }

    [Fact]
    public async Task Validate_MissingRequiredQueryParam_Severity60()
    {
        var (svc, _) = MakeParams();
        await svc.InitializeAsync();

        var result = await svc.ValidateAsync("GET", "/api/todos");

        Assert.False(result!.Valid);
        var v = Assert.Single(result.Violations);
        Assert.Equal("MISSING_PARAM", v.Type);
        Assert.Equal(60, v.Severity);
        Assert.Equal("limit", v.Field);
    }

    [Fact]
    public async Task Validate_InvalidQueryParamType_Severity30()
    {
        var (svc, _) = MakeParams();
        await svc.InitializeAsync();

        var result = await svc.ValidateAsync("GET", "/api/todos", query: new Dictionary<string, string>
        {
            ["limit"] = "not-a-number",
        });

        Assert.False(result!.Valid);
        var v = Assert.Single(result.Violations);
        Assert.Equal("TYPE_MISMATCH", v.Type);
        Assert.Equal(30, v.Severity);
    }

    [Fact]
    public async Task Validate_ValidQueryParam_Passes()
    {
        var (svc, _) = MakeParams();
        await svc.InitializeAsync();

        var result = await svc.ValidateAsync("GET", "/api/todos", query: new Dictionary<string, string>
        {
            ["limit"] = "25",
        });

        Assert.True(result!.Valid);
        Assert.Empty(result.Violations);
    }

    [Fact]
    public async Task Validate_InvalidPathParamType_Severity30()
    {
        var (svc, _) = MakeParams();
        await svc.InitializeAsync();

        var result = await svc.ValidateAsync("GET", "/api/todos/abc");

        Assert.False(result!.Valid);
        var v = Assert.Single(result.Violations);
        Assert.Equal("TYPE_MISMATCH", v.Type);
        Assert.Equal(30, v.Severity);
        Assert.Equal("id", v.Field);
    }
}
