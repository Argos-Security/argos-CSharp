using System;

namespace Argos.Core;

public class RetryCalculator
{
    private readonly ArgosConfig _config;
    private readonly Random _random = new();

    public RetryCalculator(ArgosConfig config)
    {
        _config = config;
    }

    public TimeSpan CalculateDelay(int attempt)
    {
        TimeSpan delay;

        switch (_config.RetryStrategy)
        {
            case RetryStrategy.Linear:
                delay = TimeSpan.FromMilliseconds(_config.RetryBaseDelay.TotalMilliseconds * attempt);
                break;
            case RetryStrategy.Exponential:
                delay = TimeSpan.FromMilliseconds(_config.RetryBaseDelay.TotalMilliseconds * Math.Pow(2, attempt - 1));
                break;
            default:
                delay = _config.RetryBaseDelay;
                break;
        }

        if (delay > _config.RetryMaxDelay)
        {
            delay = _config.RetryMaxDelay;
        }

        if (_config.RetryJitter)
        {
            var jitter = 0.5 + (_random.NextDouble() * 0.5);
            delay = TimeSpan.FromMilliseconds(delay.TotalMilliseconds * jitter);
        }

        return delay;
    }
}
