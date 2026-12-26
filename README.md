# Argos Security C# SDK

[![CI](https://github.com/Argos-Security/argos-CSharp/actions/workflows/ci.yml/badge.svg)](https://github.com/Argos-Security/argos-CSharp/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

The C# SDK for the Argos Security API. It ingests events using the **v2
contract** (`{payload, metadata}` with `event.type`, `event.method`,
`event.path` and `actor.ip`), checks blocklists locally, and ships adapters for
ASP.NET Core, Azure Functions (isolated worker) and legacy ASP.NET Web API.

Current version: **1.1.0** ([changelog](CHANGELOG.md)).

## Packages

| Package | Target frameworks | Purpose |
|---|---|---|
| `Argos.Sdk` | `netstandard2.0` | Core client, v2 normaliser, resilience, OpenAPI validation |
| `Argos.Sdk.AspNetCore` | `net6.0`, `net8.0`, `net9.0` | ASP.NET Core middleware + DI |
| `Argos.Sdk.AzureFunctions` | `net8.0` | Isolated-worker middleware + DI |
| `Argos.Sdk.AspNet` | `net462`, `net8.0` | `DelegatingHandler` for Web API / legacy hosts |

> The packages are not published to NuGet yet. Pack them from a checkout and
> add them from the local folder:

```bash
dotnet pack Argos.sln -c Release -o ./nupkg
dotnet add package Argos.Sdk --source ./nupkg
dotnet add package Argos.Sdk.AspNetCore --source ./nupkg   # or Argos.Sdk.AzureFunctions / Argos.Sdk.AspNet
```

## Quick start (verified output)

```csharp
using Argos;

using var client = new ArgosClient(new ArgosConfig
{
    ApiKey = "your-api-key",
    BaseUrl = "https://api.argossecops.com",
    EnvironmentId = "11111111-1111-1111-1111-111111111111",
});

var evt = await client.IngestAsync(
    new Dictionary<string, object>
    {
        ["event_type"] = "login",   // mapped to event.type
        ["user_id"] = "user123",    // mapped to actor.user_id
        ["status"] = "success",
    },
    new Dictionary<string, string>
    {
        ["externalID"] = "user123",
        ["client_ip"] = "203.0.113.10", // required -> actor.ip
    });

Console.WriteLine($"event_id     = {evt.Id}");
Console.WriteLine($"verdict      = {evt.GetVerdict()}");
Console.WriteLine($"reason       = {evt.Decision?.Reason}");
Console.WriteLine($"anomaly_score= {evt.AnomalyScore}");
```

Run the checked-in example against the strict offline stub:

```bash
python3 examples/mock_server.py 18081 &
ARGOS_BASE_URL=http://127.0.0.1:18081 dotnet run --project examples/QuickStart
```

Measured output on 2026-12-03 (.NET 10.0.15):

```
event_id     = evt_demo_1
verdict      = ALLOW
reason       = no threat signals
anomaly_score= 0.07
environment  = 11111111-1111-1111-1111-111111111111
```

## v2 event contract

Every ingest request is `POST /api/v1/ingest` with `{payload, metadata}` and the
headers `X-API-Key` and `X-Environment-ID` (never `Authorization`). A flat event
is normalised into:

```json
{
  "payload": {
    "schema_version": 2,
    "event": { "type": "login", "method": "POST", "path": "/", "timestamp": "..." },
    "actor": { "ip": "203.0.113.10", "user_id": "user123", "ua": "..." },
    "data":  { "query": {}, "headers": {}, "body": "...", "body_encoding": "json" },
    "performance": { "status_code": 200, "latency_ms": 12 }
  },
  "metadata": { "env_id": "...", "client_ip": "...", "externalID": "...", "time": "..." }
}
```

| Flat input | v2 destination | Default |
|---|---|---|
| `event_type`, `type` | `event.type` | **required**, rejected if absent |
| `method`, `http_method` | `event.method` | `POST` |
| `path`, `route`, `url` | `event.path` | `/` |
| `timestamp`, `time` | `event.timestamp` | current UTC instant |
| `client_ip`, `ip_address`, `ip`, `metadata.client_ip` | `actor.ip` | **required**, rejected if absent |
| `user_id`, `userId`, `metadata.externalID` | `actor.user_id` | absent |
| `user_agent`, `userAgent`, `metadata.userAgent` | `actor.ua` | absent |
| `body`, `query`, `headers` | `data.*` | empty maps; `body_encoding=json` when a body exists |
| `status_code`, `latency_ms` | `performance.*` | omitted |

Missing required fields throw `ArgosValidationException` **before any HTTP
call**, e.g. `Invalid v2 event: actor.ip is required`. A fully nested v2 payload
is preserved.

## Configuration

| Option | Default | Description |
|---|---|---|
| `ApiKey` | required | Argos API key |
| `BaseUrl` | `https://api.argossecops.com` | API base URL |
| `Timeout` | `30s` | HTTP timeout |
| `MaxRetries` | `3` | Retries for 5xx / transport failures |
| `RetryStrategy` | `Exponential` | `Linear` / `Exponential` |
| `CircuitBreakerThreshold` | `5` | Failures before the circuit opens |
| `CircuitBreakerTimeout` | `60s` | Time before a half-open retry |
| `QueueSize` | `1000` | Bounded async queue |
| `FlushInterval` | `5s` | Background flush period |
| `AutoBlockOnBlock` | `false` | Add the client IP on `BLOCK` |
| `BlocklistCacheTTL` | `60s` | Local blocklist cache TTL |
| `SpecCacheTTL` | `1h` | OpenAPI document cache TTL |
| `TrustedProxies` | empty | Exact proxy IPs trusted for `X-Forwarded-For` |

## Framework integration

### ASP.NET Core

```csharp
builder.Services.AddArgos(o =>
{
    o.ApiKey = "YOUR_API_KEY";
    o.BaseUrl = "https://api.argossecops.com";
});

app.UseArgos(new ArgosMiddlewareConfig
{
    Mode = "sync",              // or "async"
    IncludeBody = true,
    ExcludePaths = new List<string> { "/health" },
    IdentityHeader = "X-User-ID",
});
```

`AddArgos` registers a typed `HttpClient` and `IArgosClient` singleton through a
factory (the previous typed-client registration could not be activated).

### Azure Functions (isolated worker)

```csharp
builder.UseArgos(new ArgosFunctionMiddlewareConfig { Mode = "sync", IncludeBody = true });
services.AddArgos(o => o.ApiKey = Environment.GetEnvironmentVariable("ARGOS_API_KEY")!);
```

### Legacy ASP.NET Web API

```csharp
config.MessageHandlers.Add(new ArgosMessageHandler(client, new ArgosMessageHandlerConfig
{
    Mode = "sync",
    IncludeBody = true,
}));
```

## OpenAPI request validation

The SDK fetches `/api/v1/spec` on startup, caches it for `SpecCacheTTL`, and
attaches the result to `metadata.sdk_validation`. Violations never block
ingestion.

| Type | Severity | When |
|---|---|---|
| `UNKNOWN_ROUTE` | 80 | No path matches `method + path` |
| `MISSING_PARAM` | 60 | A required path/query/header parameter is missing |
| `INVALID_BODY` | 50 | A JSON body is not valid JSON |
| `TYPE_MISMATCH` | 30 | A path/query parameter fails its schema type |

## Capability → proving test

| Claim | Evidence |
|---|---|
| v2 payload accepted by a strict parser | `IngestContractTests.FlatEvent_IsNormalised_AndStrictParserAcceptsIt`, `NestedV2Payload_IsPreserved` |
| Invalid events rejected client-side | `IngestContractTests.MissingEventType_IsRejectedBeforeHttp`, `MissingActorIp_IsRejectedBeforeHttp` |
| Header contract, no `Authorization` | `IngestContractTests.Transport_UsesApiKeyAndEnvironmentHeaders_NotAuthorization` |
| `BLOCK` + 403 surfaced as a block | `IngestContractTests.Block403_IsSurfacedAsABlock` |
| Retry 5xx, no retry on 4xx, circuit opens | `Transport_Retries5xx_ThenOpensCircuit`, `Transport_DoesNotRetry4xx`, `CircuitBreakerTests.*` |
| 429 `Retry-After` | `Transport_Reports429RetryAfter` |
| Cache avoids repeated HTTP | `CoreUseCaseTests.CheckAccess_CachesResultAndAvoidsSecondRequest`, `BlocklistCacheTests.*` |
| Circuit fail-open on access checks | `CoreUseCaseTests.CheckAccess_OpenCircuitFailsOpenWithoutTransport` |
| Auto-block on `BLOCK` | `IngestContractTests.AutoBlock_OnBlockVerdict_AddsIpToBlocklist` |
| Async queue bounds and flushes | `CoreUseCaseTests.EventQueue_BoundsSizeAndFlushesNormalisedBatch` |
| Block / list / unblock endpoints | `CoreUseCaseTests.BlockEntity_UsesDocumentedEndpoints` |
| OpenAPI `UNKNOWN_ROUTE` / `INVALID_BODY` | `SpecValidatorTests.Validate_UnknownRoute_Severity80`, `Validate_MalformedBody_Severity50` |
| OpenAPI `MISSING_PARAM` / `TYPE_MISMATCH` | `SpecValidatorTests.Validate_MissingRequiredQueryParam_Severity60`, `Validate_InvalidPathParamType_Severity30` |
| ASP.NET Core middleware | `AspNetCoreMiddlewareTests.*` (10) |
| ASP.NET Core DI resolves client | `AddArgos_RegistersResolvableClient` |
| Legacy ASP.NET handler | `AspNetMessageHandlerTests.*` (6, net8 build of the same source) |
| Azure Functions DI/config | `AzureFunctionsTests.*` (4); middleware binding is compile-verified |
| Config defaults | `ArgosConfigTests.*` |
| Metadata validation | `ValidationTests.*` |

Full inventory and gaps: [docs/verification.md](docs/verification.md).

## Documentation

- [Architecture](docs/architecture.md)
- [Verification](docs/verification.md)
- [Benchmarks](docs/benchmarks.md)
- [Limits](docs/limits.md)
- [Changelog](CHANGELOG.md)

## Release (documented, not run here)

```bash
dotnet restore Argos.sln
dotnet test tests/Argos.Tests/Argos.Tests.csproj -c Release
dotnet pack Argos.sln -c Release -o ./nupkg
dotnet nuget push "./nupkg/*.nupkg" \
  --api-key "$NUGET_API_KEY" \
  --source https://api.nuget.org/v3/index.json \
  --skip-duplicate

git tag v1.1.0 && git push origin v1.1.0    # triggers .github/workflows/publish.yml
```

The release workflow runs only on `v*` tags; it never publishes from a pull
request. Do not run the push command until `NUGET_API_KEY` and a release
decision exist.

## License

MIT. See [LICENSE](LICENSE). Copyright (C) 2026 Argos-Security <contact@argossecops.com>.
