# Changelog

All notable changes to the Argos C# SDK. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/); the project uses
semantic versioning.

## [1.1.0]

### Changed

- NuGet package IDs are `Argos.Sdk`, `Argos.Sdk.AspNetCore`,
  `Argos.Sdk.AzureFunctions` and `Argos.Sdk.AspNet`. The old `Argos` ID belongs
  to an unrelated project on nuget.org.
- The package project URL points at the public documentation rather than the
  private source repository.
 — 2026-12-03

### Added

- v2 payload normaliser (`EventNormalizer.NormalizePayload`): flat events are
  mapped to `{schema_version, event, actor, data}` with `POST` / `/` defaults;
  nested v2 payloads are preserved.
- Client-side rejection of invalid events with a field-naming
  `ArgosValidationException` before any HTTP call.
- Strict test handler that parses requests like the real ingestion service and
  returns 400 / 403 + `verdict: BLOCK`.
- Tests for the header contract (`X-API-Key`, `X-Environment-ID`, no
  `Authorization`), flat/nested normalisation, batch validation and auto-block.
- OpenAPI `MISSING_PARAM` (60) and `TYPE_MISMATCH` (30) validation.
- ASP.NET Core middleware tests, legacy handler tests, DI tests for ASP.NET Core
  and Azure Functions, config-default tests, core use-case tests.
- Benchmark harness (`benchmarks/Argos.Benchmarks`) with measured numbers.
- Runnable offline quick start (`examples/QuickStart`) and strict mock server.
- CI matrix on .NET 8/9/10, all-target build with analyzers +
  warnings-as-errors, `dotnet format` gate, package/pack job, and a tag-only
  NuGet release workflow.
- `docs/architecture.md`, `docs/verification.md`, `docs/benchmarks.md`,
  `docs/limits.md`, MIT `LICENSE`, solution file, `Directory.Build.props`.

### Changed

- `Argos.AspNetCore` now multi-targets `net6.0`, `net8.0`, `net9.0`;
  `Argos.AspNet` multi-targets `net462` and `net8.0`.
- `AddArgos` registers `IArgosClient` through a factory with a named
  `HttpClient`; the previous typed-client registration could not be activated.
- `HttpArgosTransport` retries 5xx, no longer records success on error responses,
  and short-circuits when the circuit is open.
- JSON dependency pinned to `System.Text.Json` 8.0.5 for .NET 6 compatibility.
- `ResponseInterpreter` maps `event_id` to `Id` and preserves the top-level
  `reason` in `Decision`.
- Hardcoded demo API key removed from test/demo apps.

### Fixed

- Circuit breaker no longer stays closed after server errors.
- `BLOCK` + HTTP 403 is surfaced as a blocked `Event`, not an authentication
  error.
- OpenAPI taxonomy now matches the documented severity table.
- CI integration job is hermetic: it boots
  `test-apps/_scripts/mock-argos.py` on the runner and drives the ASP.NET Core
  demo against it through `ARGOS_BASE_URL`, so it no longer depends on the
  hosted API or a repository secret. Failures now surface the app/mock logs.

## [1.0.0] — 2026-01-01

- Initial SDK (core, ASP.NET Core, Azure Functions, legacy ASP.NET adapters).
