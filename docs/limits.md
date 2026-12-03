# Limits

Known constraints and deliberately unsupported behaviour. Claims the real API
contract does not support are listed in
[verification.md](verification.md#claim-inventory) and corrected in the README.

## Platform

- Core: `netstandard2.0`.
- ASP.NET Core adapter: `net6.0`, `net8.0`, `net9.0`. .NET 6 is end-of-life;
  it is built for compatibility, not support.
- Azure Functions adapter: `net8.0` (isolated worker).
- Legacy adapter: `net462` (plus `net8.0` so its behaviour can be tested on
  Linux). Running on .NET Framework requires Windows/IIS; the Linux CI only
  compiles `net462`.

## Distribution

- No package has been published. The tag-only release workflow expects
  `NUGET_API_KEY` and refuses to publish without it.
- `dotnet pack` produces `Argos`, `Argos.AspNetCore`, `Argos.AzureFunctions` and
  `Argos.AspNet`.

## Contract coverage

- The SDK normalises flat events and validates required fields; it does not
  validate arbitrary JSON bodies against the OpenAPI schema (only that a JSON
  body parses).
- OpenAPI `parameters` support covers `path`, `query` and `header` with
  `integer`/`number`/`boolean` checks. `$ref` parameters are ignored, and
  request-body schema validation is not implemented.
- `X-Session-ID` is not sent as a header; a session id travels in the payload.
- 429 responses are surfaced as `ArgosRateLimitException` with `RetryAfter`;
  automatic retry after a rate limit is the caller's responsibility.
- 4xx responses other than 429 are never retried.

## Resilience

- Circuit breaker and cache are process-local.
- In async mode a full queue drops the oldest event. A failed flush is caught
  and the events are lost (C# `EventQueueUseCase` does not re-queue, unlike the
  Java SDK).
- `ArgosClient.Dispose()` flushes once; failures are swallowed.
- Programmatic blocklist checks fail open when the circuit is open or the
  transport throws.

## Middleware

- All adapters fail open on Argos errors.
- `IncludeBody` buffers the whole request body in memory.
- Azure Functions middleware modifies only the request path; it does not inject
  response headers after the function executes (documented in code).
- Trusted proxies are matched by exact IP; CIDR matching is not implemented in
  C# (Java supports it).
- The ASP.NET Core middleware does not restore a rewindable request body for
  downstream readers after reading it (it calls `EnableBuffering` and rewinds).
- Azure Functions middleware has no behavioural unit test; the `FunctionContext`
  binding requires the Functions host.

## Verification

- CI's integration job is hermetic: it boots
  `test-apps/_scripts/mock-argos.py` locally and points the demo at it via
  `ARGOS_BASE_URL`. It exercises the real SDK → HTTP → verdict path but not the
  hosted service, so the hosted API is still unverified from CI.
- `net462` is compile-only on Linux.
- The `todo/` demos are excluded from the solution and CI.
