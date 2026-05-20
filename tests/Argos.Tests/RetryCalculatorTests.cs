using System;
using Xunit;
using Argos;
using Argos.Domain.Resilience;

namespace Argos.Tests;

public class RetryCalculatorTests
{
    [Fact]
    public void CalculateDelay_LinearStrategy_ReturnsCorrectDelay()
    {
        var config = new ArgosConfig
        {
            RetryStrategy = RetryStrategy.Linear,
            RetryBaseDelay = TimeSpan.FromMilliseconds(100),
            RetryJitter = false
        };
        var calc = new RetryCalculator(config);

        var delay1 = calc.CalculateDelay(1);
        var delay2 = calc.CalculateDelay(2);

        Assert.Equal(TimeSpan.FromMilliseconds(100), delay1);
        Assert.Equal(TimeSpan.FromMilliseconds(200), delay2);
    }

    [Fact]
    public void CalculateDelay_ExponentialStrategy_ReturnsCorrectDelay()
    {
        var config = new ArgosConfig
        {
            RetryStrategy = RetryStrategy.Exponential,
            RetryBaseDelay = TimeSpan.FromMilliseconds(100),
            RetryJitter = false
        };
        var calc = new RetryCalculator(config);

        var delay1 = calc.CalculateDelay(1); // 100 * 2^0
        var delay2 = calc.CalculateDelay(2); // 100 * 2^1
        var delay3 = calc.CalculateDelay(3); // 100 * 2^2

        Assert.Equal(TimeSpan.FromMilliseconds(100), delay1);
        Assert.Equal(TimeSpan.FromMilliseconds(200), delay2);
        Assert.Equal(TimeSpan.FromMilliseconds(400), delay3);
    }

    [Fact]
    public void CalculateDelay_RespectsMaxDelay()
    {
        var config = new ArgosConfig
        {
            RetryStrategy = RetryStrategy.Exponential,
            RetryBaseDelay = TimeSpan.FromMilliseconds(100),
            RetryMaxDelay = TimeSpan.FromMilliseconds(300),
            RetryJitter = false
        };
        var calc = new RetryCalculator(config);

        var delay3 = calc.CalculateDelay(3); // Should be 400 without max
        
        Assert.Equal(TimeSpan.FromMilliseconds(300), delay3);
    }
}
