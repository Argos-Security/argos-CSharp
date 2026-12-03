# Architecture

## Purpose

`argos-CSharp` is a multi-framework .NET client for the Argos Security API. It
owns five concerns:

1. **Wire contract** — `{payload, metadata}` + `X-API-Key` / `X-Environment-ID`.
2. **v2 normalisation** — flat events become `{schema_version, event, actor,
   data}`, or are rejected before I/O.
3. **Resilience** — retries for 5xx/transport errors and a process-local
   circuit breaker.
4. **Local acceleration** — TTL blocklist cache and an async event queue.
5. **Request validation** — optional OpenAPI validation attached to metadata.

Scoring is server-side; the SDK transports and interprets verdicts.

## Projects

```
src/Argos                     core (netstandard2.0)
├── Composition/ArgosClient   facade + composition root
├── Application/
│   ├── UseCases/             ingest, batch, access, block, queue, health…
│   └── Services/             ResponseInterpreter, SpecValidationService
├── Domain/
│   ├── Events/               EventNormalizer (v2 payload + metadata)
│   ├── Validation/           MetadataValidator, OpenApiSpec/Validator
│   ├── Resilience/           CircuitBreaker, RetryCalculator
│   ├── Caching/              BlocklistCache
│   ├── Models/               Event, Decision, BlockStatus, …
│   └── Exceptions/           typed ArgosException hierarchy
├── Ports/                    IArgosTransport, ISpecSource, IClock, IDiagnostics
└── Adapters/                 HttpArgosTransport, HttpSpecSource, SystemClock

src/Argos.AspNetCore         middleware + AddArgos/UseArgos (net6/net8/net9)
src/Argos.AzureFunctions     isolated-worker middleware + DI (net8)
src/Argos.AspNet             DelegatingHandler (net462 + net8 for tests)
```

## Ingest flow

```
payload + metadata
  │
  ▼
EventNormalizer.NormalizePayload     required: event.type/method/path, actor.ip
  │                                  schema_version = 2
  ▼
EventNormalizer.Normalize(metadata)  env_id, client_ip, externalID
  │
  ▼
MetadataValidator.Validate           dot-free metadata keys
  │
  ▼
SpecValidationService.ValidateAsync  optional; attaches metadata.sdk_validation
  │
  ▼
HttpArgosTransport.SendAsync
  ├── circuit open? -> ArgosCircuitOpenException (no HTTP)
  ├── headers: X-API-Key, X-Environment-ID, X-Argos-Schema-Version: 2
  ├── 2xx  -> ResponseInterpreter -> Event
  ├── 403  -> Event with BLOCK verdict (not a generic error)
  ├── 429  -> ArgosRateLimitException(RetryAfter)
  ├── 5xx  -> record failure, retry, then ArgosException
  └── 4xx  -> ArgosException (no retry, no breaker failure)
```

Batch ingest normalises each event and sends `{events:[{payload, metadata}]}`.

## Concurrency

- `EventQueueUseCase` uses `ConcurrentQueue` + `SemaphoreSlim(1)`; a full queue
  drops the oldest event.
- A `System.Threading.Timer` flushes at `FlushInterval`; `Dispose()` flushes and
  disposes the timer.
- `BlocklistCache` is a `ConcurrentDictionary` with UTC expiry.
- `CircuitBreaker` is lock-protected; `IsOpen` auto-closes after the timeout.
- The transport and all use cases are safe for concurrent callers.

## Framework adapters

All three adapters share the same decision sequence: exclude path → resolve IP
and identity → blocklist check → sync ingest or async enqueue → on `BLOCK`
return 403 with `X-Argos-Verdict: BLOCK` → otherwise continue. Argos failures
fail open.

- **ASP.NET Core**: `RequestDelegate` middleware on `HttpContext`;
  `AddArgos` registers a named `HttpClient` + `IArgosClient`.
- **Azure Functions**: `IFunctionsWorkerMiddleware` over `HttpRequestData`.
- **ASP.NET Web API**: `DelegatingHandler`; the same file builds for `net462`
  and `net8.0` (the latter is what the unit tests exercise).

## Error model

`ArgosException` carries status and response body. Subtypes distinguish auth,
rate limit, circuit-open and validation. `BLOCK` is **not** an exception: it is
a successful `Event` with `GetVerdict() == "BLOCK"`, matching the HTTP 403 body
`{verdict:"BLOCK"}`.

## Test architecture

- `StrictHttpHandler` parses the outgoing body like
  `services/ingestion/internal/domain/event.go`, enforces headers and required
  fields, and returns 400 / 403 + BLOCK.
- `SequenceHandler` scripts 5xx/4xx/429 sequences for transport tests.
- `AspNetCoreMiddlewareTests` uses `DefaultHttpContext`; `AspNetMessageHandlerTests`
  uses a stub `HttpMessageHandler`; DI tests build a real `ServiceProvider`.
- `AzureFunctionsTests` covers DI and configuration; the middleware's
  `FunctionContext` binding is compile-verified, not unit-tested.
