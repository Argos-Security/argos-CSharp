using System;

namespace Argos;

public class ArgosConfig
{
    public string ApiKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api.argossecops.com";
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
    public int MaxRetries { get; set; } = 3;
    public RetryStrategy RetryStrategy { get; set; } = RetryStrategy.Exponential;
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromMilliseconds(500);
    public TimeSpan RetryMaxDelay { get; set; } = TimeSpan.FromSeconds(30);
    public bool RetryJitter { get; set; } = true;
    public int CircuitBreakerThreshold { get; set; } = 5;
    public TimeSpan CircuitBreakerTimeout { get; set; } = TimeSpan.FromSeconds(60);
    public int QueueSize { get; set; } = 1000;
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromSeconds(5);
    public bool AutoBlockOnBlock { get; set; } = false;
    public TimeSpan AutoBlockTTL { get; set; } = TimeSpan.FromHours(1);
    public string[] TrustedProxies { get; set; } = Array.Empty<string>();
    public string EnvironmentId { get; set; } = string.Empty;
    public TimeSpan BlocklistCacheTTL { get; set; } = TimeSpan.FromSeconds(60);
    public TimeSpan SpecCacheTTL { get; set; } = TimeSpan.FromHours(1);
}
