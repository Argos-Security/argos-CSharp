using System;
using System.Collections.Concurrent;

namespace Argos.Domain.Caching;

/// <summary>
/// Process-local cache of blocklist lookups. Pure in-memory; no I/O.
/// </summary>
public class BlocklistCache
{
    private class Entry
    {
        public bool Blocked { get; set; }
        public string? Reason { get; set; }
        public DateTime ExpiresAt { get; set; }
    }

    private readonly TimeSpan _ttl;
    private readonly ConcurrentDictionary<string, Entry> _cache = new();

    public BlocklistCache(TimeSpan ttl) => _ttl = ttl;

    public (bool Found, bool Blocked, string? Reason) Get(string key)
    {
        if (_cache.TryGetValue(key, out var entry))
        {
            if (DateTime.UtcNow < entry.ExpiresAt)
                return (true, entry.Blocked, entry.Reason);

            _cache.TryRemove(key, out _);
        }
        return (false, false, null);
    }

    public void Set(string key, bool blocked, string? reason)
    {
        _cache[key] = new Entry
        {
            Blocked = blocked,
            Reason = reason,
            ExpiresAt = DateTime.UtcNow.Add(_ttl),
        };
    }
}
