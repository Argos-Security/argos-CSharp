using System;

namespace Argos.Domain.Resilience;

/// <summary>
/// Computes the delay before retry attempt N. Pure — no I/O, no sleeping.
/// </summary>
public class RetryCalculator
{
    private readonly ArgosConfig _config;
    private readonly Random _random = new();

    public RetryCalculator(ArgosConfig config) => _config = config;

    public TimeSpan CalculateDelay(int attempt)
    {
        TimeSpan delay = _config.RetryStrategy switch
        {
            RetryStrategy.Linear      => TimeSpan.FromMilliseconds(_config.RetryBaseDelay.TotalMilliseconds * attempt),
            RetryStrategy.Exponential => TimeSpan.FromMilliseconds(_config.RetryBaseDelay.TotalMilliseconds * Math.Pow(2, attempt - 1)),
            _                          => _config.RetryBaseDelay,
        };

        if (delay > _config.RetryMaxDelay) delay = _config.RetryMaxDelay;

        if (_config.RetryJitter)
        {
            var jitter = 0.5 + (_random.NextDouble() * 0.5);
            delay = TimeSpan.FromMilliseconds(delay.TotalMilliseconds * jitter);
        }
        return delay;
    }
}
