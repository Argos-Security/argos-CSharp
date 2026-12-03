using System;
using Argos;
using Xunit;

namespace Argos.Tests;

public class ArgosConfigTests
{
    [Fact]
    public void Defaults_MatchTheDocumentedTable()
    {
        var config = new ArgosConfig();

        Assert.Equal("https://api.argossecops.com", config.BaseUrl);
        Assert.Equal(TimeSpan.FromSeconds(30), config.Timeout);
        Assert.Equal(3, config.MaxRetries);
        Assert.Equal(RetryStrategy.Exponential, config.RetryStrategy);
        Assert.True(config.RetryJitter);
        Assert.Equal(5, config.CircuitBreakerThreshold);
        Assert.Equal(TimeSpan.FromSeconds(60), config.CircuitBreakerTimeout);
        Assert.Equal(1000, config.QueueSize);
        Assert.Equal(TimeSpan.FromSeconds(5), config.FlushInterval);
        Assert.False(config.AutoBlockOnBlock);
        Assert.Equal(TimeSpan.FromSeconds(60), config.BlocklistCacheTTL);
        Assert.Equal(TimeSpan.FromHours(1), config.SpecCacheTTL);
        Assert.Empty(config.TrustedProxies);
        Assert.Equal(string.Empty, config.EnvironmentId);
    }

    [Fact]
    public void Properties_AreSettable()
    {
        var config = new ArgosConfig
        {
            ApiKey = "k",
            BaseUrl = "http://localhost:1234",
            MaxRetries = 0,
            QueueSize = 10,
            AutoBlockOnBlock = true,
            TrustedProxies = new[] { "10.0.0.0/8" },
            EnvironmentId = "env",
        };

        Assert.Equal("k", config.ApiKey);
        Assert.Equal("http://localhost:1234", config.BaseUrl);
        Assert.Equal(0, config.MaxRetries);
        Assert.Equal(10, config.QueueSize);
        Assert.True(config.AutoBlockOnBlock);
        Assert.Single(config.TrustedProxies);
        Assert.Equal("env", config.EnvironmentId);
    }
}
