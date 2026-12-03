# Verification

## Reproduce

```bash
dotnet restore Argos.sln
dotnet build Argos.sln -c Release -warnaserror
dotnet test tests/Argos.Tests/Argos.Tests.csproj -c Release
dotnet format Argos.sln --verify-no-changes --no-restore
dotnet run -c Release --project benchmarks/Argos.Benchmarks
```

At the time of writing: **67 tests, 0 failures, 0 skipped** on .NET 10.0.15.
CI runs the suite on .NET 8, 9 and 10, and builds every target framework
(`netstandard2.0`, `net6.0`, `net8.0`, `net9.0`, `net462`) with analyzers and
warnings-as-errors.

## Claim inventory

Legend: **Proved** = a test fails if the behaviour is removed. **Build-enforced**
= compiler/CI gate. **Compile-only** = builds, no behavioural test. **Limited** =
implemented with a documented constraint. **Server-side** = not the SDK.

| # | Claim | Status | Evidence |
|---|-------|--------|----------|
| 1 | Multi-framework: ASP.NET Core .NET 6/8/9 | Proved/build | `Argos.AspNetCore` builds all three; `AspNetCoreMiddlewareTests` (10) |
| 2 | Azure Functions isolated worker | Partial | `Argos.AzureFunctions` builds; `AzureFunctionsTests` (4) cover DI/config; `FunctionContext` binding is compile-only |
| 3 | Legacy ASP.NET 4.6+ | Proved/build | `Argos.AspNet` builds `net462`; the same handler source is tested via its `net8.0` build (`AspNetMessageHandlerTests`, 6) |
| 4 | Request uses `X-API-Key` + `X-Environment-ID`, not `Authorization` | Proved | `IngestContractTests.Transport_UsesApiKeyAndEnvironmentHeaders_NotAuthorization` |
| 5 | v2 payload accepted by the real parser contract | Proved | strict `StrictHttpHandler` in `IngestContractTests` |
| 6 | Flat event normalised with defaults | Proved | `FlatEvent_IsNormalised_AndStrictParserAcceptsIt` |
| 7 | Nested v2 event preserved | Proved | `NestedV2Payload_IsPreserved` |
| 8 | Missing `event.type` rejected client-side | Proved | `MissingEventType_IsRejectedBeforeHttp` (0 HTTP requests) |
| 9 | Missing `actor.ip` rejected client-side | Proved | `MissingActorIp_IsRejectedBeforeHttp` (0 HTTP requests) |
| 10 | Batch normalised and validated | Proved | `Batch_IsNormalisedAndValidated`, `Batch_InvalidEvent_IsRejectedBeforeHttp` |
| 11 | 403 `verdict: BLOCK` surfaced as block | Proved | `Block403_IsSurfacedAsABlock` |
| 12 | 5xx retried; circuit opens | Proved | `Transport_Retries5xx_ThenOpensCircuit` |
| 13 | 4xx not retried | Proved | `Transport_DoesNotRetry4xx` |
| 14 | 429 `Retry-After` propagated | Proved | `Transport_Reports429RetryAfter` |
| 15 | Retry delay math | Proved | `RetryCalculatorTests` (3) |
| 16 | Circuit breaker threshold/reset/timeout | Proved | `CircuitBreakerTests` (4) |
| 17 | Local blocklist cache TTL | Proved | `BlocklistCacheTests` (3), `CoreUseCaseTests.CheckAccess_CachesResultAndAvoidsSecondRequest` |
| 18 | Circuit fail-open on access checks | Proved | `CheckAccess_OpenCircuitFailsOpenWithoutTransport` |
| 19 | IP + user status combined | Proved | `CheckAccess_CombinesIpAndUserReasons` |
| 20 | Block / list / unblock endpoints | Proved | `BlockEntity_UsesDocumentedEndpoints` |
| 21 | Auto-block on BLOCK | Proved | `AutoBlock_OnBlockVerdict_AddsIpToBlocklist` |
| 22 | Async queue bounded + flush | Proved | `EventQueue_BoundsSizeAndFlushesNormalisedBatch` |
| 23 | Environment detection | Proved | `GetDecision_HealthAndDetectEnvironment` |
| 24 | OpenAPI `UNKNOWN_ROUTE` (80) | Proved | `SpecValidatorTests` |
| 25 | OpenAPI `INVALID_BODY` (50) | Proved | `SpecValidatorTests` |
| 26 | OpenAPI `MISSING_PARAM` (60) | Proved | `Validate_MissingRequiredQueryParam_Severity60` |
| 27 | OpenAPI `TYPE_MISMATCH` (30) | Proved | `Validate_InvalidPathParamType_Severity30` |
| 28 | Spec TTL refresh | Proved | `Validate_RefreshesAfterTtl` |
| 29 | ASP.NET Core middleware (block/async/sync/body/proxy) | Proved | `AspNetCoreMiddlewareTests` (10) |
| 30 | DI resolves `IArgosClient` | Proved | `AddArgos_RegistersResolvableClient` (ASP.NET + Azure) |
| 31 | Metadata validation | Proved | `ValidationTests` (3) |
| 32 | Configuration defaults | Proved | `ArgosConfigTests` (2) |
| 33 | "Near-zero latency" local cache | Proved + measured | test 17; 45.4 ns/op hit (`docs/benchmarks.md`) |
| 34 | Retry/circuit do not kill availability | Proved | tests 12–14; breaker opens and fails fast |
| 35 | Analyzer/format cleanliness | Build-enforced | `dotnet build -warnaserror`, `dotnet format --verify-no-changes` |
| 36 | NuGet publication | **Not yet published** | Release workflow is tag-only and requires `NUGET_API_KEY`; not run |
| 37 | "Automatically blocking threats" (server ML) | Server-side | SDK surfaces and optionally auto-blocks a BLOCK verdict; scoring is not in this repo |
| 38 | Trusted proxies support CIDR | **Not supported (C#)** | C# matches exact proxy IPs; Java supports CIDR. Documented in limits. |
| 39 | Azure middleware behavioural coverage | **Gap** | Compile + DI/config only; needs `func` host for integration |

## Strict mock

`tests/Argos.Tests/Support/StrictHttpHandler.cs` enforces:

- non-empty `X-API-Key` (401) and `X-Environment-ID` (400);
- `payload.schema_version == 2`;
- `event.type`, `event.method`, `event.path`, `actor.ip`;
- every packet in `/api/v1/ingest/batch`;
- 403 with `{"verdict":"BLOCK",...}` for blocked events.

The old permissive mocks are retained only for non-ingest endpoints and
scripted 5xx/4xx/429 transport tests.

## Known gaps

- No live-API integration test: CI cannot rely on durable Argos credentials or
  egress to the hosted gateway. The integration job instead boots the hermetic
  mock at `test-apps/_scripts/mock-argos.py` and drives the ASP.NET Core demo
  against it, so the SDK's HTTP/verdict path is covered end to end without a
  network dependency.
- Azure Functions middleware has no behavioural unit test (binding requires the
  Functions host); its DI and config are tested.
- `net462` is compile-verified only on Linux (no Mono test host).
- The `todo/` demos are not part of the solution or CI.
