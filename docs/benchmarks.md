# Benchmarks

These numbers support or refute the README's performance claims. They measure
SDK code paths, not gateway latency.

## Environment

| Field | Value |
|---|---|
| Date | 2026-12-03 |
| .NET | 10.0.15 |
| OS | Linux x86_64 (Arch), container host |
| Harness | `benchmarks/Argos.Benchmarks` (Stopwatch, 5 rounds, median) |
| Iterations | 200,000 per round (1,000,000 for `RecordSuccess`) |
| Warm-up | 3× iterations, capped at 1,000,000 |

## Reproduce

```bash
dotnet run -c Release --project benchmarks/Argos.Benchmarks -- 200000
```

## Measured results

| Operation | ns/op | ops/s | What it supports |
|---|---:|---:|---|
| `EventNormalizer.NormalizePayload` (flat) | 1,052.9 | 949,764 | v2 normalisation overhead |
| `BlocklistCache.Get` (hit) | **45.4** | **22,049,015** | "near-zero latency" local cache |
| `RetryCalculator.CalculateDelay` (attempt 3) | 39.0 | 25,658,460 | retry arithmetic is negligible |
| `CircuitBreaker.IsOpen` (closed) | 14.4 | 69,389,030 | breaker check is cheap |
| `CircuitBreaker.RecordSuccess` | 14.5 | 69,147,686 | success bookkeeping is cheap |

## Interpretation

- A cache hit costs **~45 ns** on the calling thread, so the README's
  "near-zero latency overhead" for repeated blocklist lookups is true for the
  cache path. The first lookup performs HTTP.
- v2 normalisation costs **~1.1 µs** per event and allocates new dictionaries.
  It is small relative to a network round trip, but it is not free; batch ingest
  pays it per event.
- Retry and circuit-breaker bookkeeping are tens of nanoseconds and do not
  meaningfully affect request latency.

## Caveats

- Single host, single process, JIT-dependent; treat as an order of magnitude.
- Stopwatch-based, not BenchmarkDotNet: no fork isolation, no hardware counters,
  but the same warm-up/median discipline.
- Does not measure HTTP, TLS, DNS, JSON serialisation in `HttpArgosTransport`, or
  server time.
- `BlocklistCache.Get` measures the hit path only.
