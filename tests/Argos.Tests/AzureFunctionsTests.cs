using System;
using Argos;
using Argos.AzureFunctions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Argos.Tests;

public class AzureFunctionsTests
{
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

    [Fact]
    public void MiddlewareConfig_HasDocumentedDefaults()
    {
        var config = new ArgosFunctionMiddlewareConfig();

        Assert.Equal("async", config.Mode);
        Assert.False(config.IncludeHeaders);
        Assert.False(config.IncludeBody);
        Assert.True(config.CheckBlocklist);
        Assert.Equal("X-User-ID", config.IdentityHeader);
        Assert.Empty(config.ExcludePaths);
    }

    [Fact]
    public void Middleware_AcceptsNullConfig()
    {
        var client = new Mock<IArgosClient>();
        var middleware = new ArgosFunctionMiddleware(client.Object, null);
        Assert.NotNull(middleware);
    }
}
