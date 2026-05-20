using System;
using System.Threading;
using Xunit;
using Argos.Domain.Caching;

namespace Argos.Tests;

public class BlocklistCacheTests
{
    [Fact]
    public void Get_EmptyCache_ReturnsNotFound()
    {
        var cache = new BlocklistCache(TimeSpan.FromMinutes(1));
        var result = cache.Get("ip:1.1.1.1");
        
        Assert.False(result.Found);
    }

    [Fact]
    public void SetAndGet_ValidEntry_ReturnsCachedValue()
    {
        var cache = new BlocklistCache(TimeSpan.FromMinutes(1));
        cache.Set("ip:1.1.1.1", true, "bad ip");
        
        var result = cache.Get("ip:1.1.1.1");
        
        Assert.True(result.Found);
        Assert.True(result.Blocked);
        Assert.Equal("bad ip", result.Reason);
    }

    [Fact]
    public void Get_ExpiredEntry_ReturnsNotFound()
    {
        var cache = new BlocklistCache(TimeSpan.FromMilliseconds(100));
        cache.Set("ip:1.1.1.1", true, "bad ip");
        
        Thread.Sleep(150); // wait for expiry
        
        var result = cache.Get("ip:1.1.1.1");
        
        Assert.False(result.Found);
    }
}
