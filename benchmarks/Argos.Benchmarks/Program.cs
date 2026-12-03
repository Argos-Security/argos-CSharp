using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Argos;
using Argos.Domain.Caching;
using Argos.Domain.Events;
using Argos.Domain.Resilience;

namespace Argos.Benchmarks;

/// <summary>
/// Dependency-free micro-benchmark harness. Not BenchmarkDotNet: the SDK has a
/// zero-extra-dependency posture and these numbers only need to support or
/// refute the README's performance claims. See docs/benchmarks.md.
/// </summary>
public static class Program
{
    private const int Rounds = 5;
    private static long _sink;

    public static void Main(string[] args)
    {
        var iterations = args.Length > 0 && int.TryParse(args[0], out var n) ? n : 200_000;
        Console.WriteLine("Argos C# SDK benchmark");
        Console.WriteLine($".NET: {Environment.Version}");
        Console.WriteLine($"Iterations per round: {iterations}, rounds: {Rounds}");
        Console.WriteLine();

        var payload = new Dictionary<string, object>
        {
            ["event_type"] = "login",
            ["user_id"] = "user-123",
            ["ip_address"] = "203.0.113.10",
            ["body"] = "{\"items\":[1,2,3]}",
            ["query"] = "page=2&sort=asc",
        };
        var metadata = new Dictionary<string, string> { ["client_ip"] = "203.0.113.10" };
        Bench("EventNormalizer.NormalizePayload (flat)", iterations, () =>
        {
            var p = EventNormalizer.NormalizePayload(payload, metadata);
            return p.Count;
        });

        var cache = new BlocklistCache(TimeSpan.FromHours(1));
        cache.Set("ip:203.0.113.10", true, "bench");
        Bench("BlocklistCache.Get (hit)", iterations, () =>
        {
            var (found, blocked, _) = cache.Get("ip:203.0.113.10");
            return found && blocked ? 1 : 0;
        });

        var config = new ArgosConfig
        {
            RetryStrategy = RetryStrategy.Exponential,
            RetryBaseDelay = TimeSpan.FromMilliseconds(500),
            RetryMaxDelay = TimeSpan.FromSeconds(30),
            RetryJitter = true,
        };
        var retry = new RetryCalculator(config);
        Bench("RetryCalculator.CalculateDelay (attempt 3)", iterations, () =>
            (int)retry.CalculateDelay(3).TotalMilliseconds);

        var breaker = new CircuitBreaker(5, TimeSpan.FromSeconds(1));
        Bench("CircuitBreaker.IsOpen (closed)", iterations, () => breaker.IsOpen() ? 1 : 0);
        Bench("CircuitBreaker.RecordSuccess", iterations * 5, () =>
        {
            breaker.RecordSuccess();
            return 1;
        });

        Console.WriteLine();
        Console.WriteLine($"sink={_sink} (prevents dead-code elimination)");
    }

    private static void Bench(string name, int iterations, Func<int> op)
    {
        var warmup = Math.Min(iterations * 3, 1_000_000);
        for (var i = 0; i < warmup; i++) _sink += op();

        var samples = new List<double>(Rounds);
        for (var round = 0; round < Rounds; round++)
        {
            var sw = Stopwatch.StartNew();
            long local = 0;
            for (var i = 0; i < iterations; i++) local += op();
            sw.Stop();
            _sink += local;
            samples.Add(sw.Elapsed.TotalNanoseconds / iterations);
        }
        samples.Sort();
        var median = samples[samples.Count / 2];
        Console.WriteLine($"{name,-46} {median,10:F1} ns/op {1_000_000_000.0 / median,14:F0} ops/s");
    }
}
