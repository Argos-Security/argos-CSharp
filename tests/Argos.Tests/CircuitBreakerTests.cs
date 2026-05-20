using System;
using Xunit;
using Argos.Domain.Resilience;
using System.Threading;

namespace Argos.Tests;

public class CircuitBreakerTests
{
    [Fact]
    public void IsOpen_Initially_ReturnsFalse()
    {
        var cb = new CircuitBreaker(5, TimeSpan.FromSeconds(60));
        Assert.False(cb.IsOpen());
    }

    [Fact]
    public void IsOpen_AfterThresholdFailures_ReturnsTrue()
    {
        var cb = new CircuitBreaker(3, TimeSpan.FromSeconds(60));
        cb.RecordFailure();
        cb.RecordFailure();
        cb.RecordFailure();

        Assert.True(cb.IsOpen());
    }

    [Fact]
    public void RecordSuccess_ResetsFailures()
    {
        var cb = new CircuitBreaker(3, TimeSpan.FromSeconds(60));
        cb.RecordFailure();
        cb.RecordFailure();
        cb.RecordSuccess();
        cb.RecordFailure();

        Assert.False(cb.IsOpen());
    }

    [Fact]
    public void IsOpen_AfterTimeout_ReturnsFalse()
    {
        var cb = new CircuitBreaker(2, TimeSpan.FromMilliseconds(100));
        cb.RecordFailure();
        cb.RecordFailure();

        Assert.True(cb.IsOpen());

        Thread.Sleep(150); // wait for timeout

        Assert.False(cb.IsOpen());
    }
}
