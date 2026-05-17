# Argos Security C# SDK (`Argos`)

The official C# SDK for integrating the Argos Security platform into your .NET applications.

Argos acts as an intelligent security layer, capturing incoming HTTP requests, analyzing them via machine learning for malicious patterns, and automatically blocking threats (like bots, scrapers, and malicious payloads) before they reach your core application logic.

## 🌟 Key Features

- **Multi-Framework Support:** Native integrations for modern ASP.NET Core, legacy ASP.NET (System.Web), and Azure Functions.
- **Circuit Breaker & Retry:** Built-in resilience. If the Argos API is unreachable, the SDK gracefully opens the circuit and allows traffic through (fail-open) so your application never goes down.
- **Local Caching:** Frequently accessed blocklist data is cached locally to ensure near-zero latency overhead.
- **Sync & Async Modes:** Block threats in real-time (Sync) or ingest events in the background for out-of-band analysis (Async).
- **Auto-Blocking:** Option to automatically add malicious IPs to your environment's blocklist.

---

## 📦 Installation

The SDK is divided into a core package and framework-specific integration packages.

### 1. Install the Core Package
```bash
dotnet add package Argos
```

### 2. Install the Integration Package (Choose your framework)

**For modern ASP.NET Core (.NET 6 / 8 / 9)**
```bash
dotnet add package Argos.AspNetCore
```

**For Azure Functions (Isolated Worker)**
```bash
dotnet add package Argos.AzureFunctions
```

**For legacy ASP.NET Web API (System.Web / .NET Framework 4.6+)**
```bash
dotnet add package Argos.AspNet
```

---

## 🚀 Quick Start & Integration

### 1. ASP.NET Core (`Argos.AspNetCore`)
Perfect for Minimal APIs, MVC, Web API, and Blazor Server.

```csharp
using Argos;
using Argos.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// 1. Configure the Core SDK
builder.Services.AddArgos(options =>
{
    options.ApiKey = "YOUR_API_KEY";
    options.BaseUrl = "https://api.argossecops.com";
    options.AutoBlockOnBlock = true;
});

var app = builder.Build();

// Initialize the client (auto-detects environment ID)
var argosClient = app.Services.GetRequiredService<IArgosClient>();
app.Lifetime.ApplicationStarted.Register(async () => await argosClient.InitializeAsync());

// 2. Add the Middleware
app.UseArgos(new ArgosMiddlewareConfig
{
    Mode = "sync",                  // "sync" blocks in real-time, "async" queues events
    IncludeBody = true,             // Include request body for deep ML analysis
    ExcludePaths = ["/health"],     // Skip Argos on health checks
    IdentityHeader = "X-User-ID"    // Header used to identify users
});

app.MapGet("/", () => "Hello World!");

app.Run();
```

### 2. Azure Functions (`Argos.AzureFunctions`)
For Serverless APIs using the Isolated Worker model.

```csharp
using Argos;
using Argos.AzureFunctions;
using Microsoft.Extensions.Hosting;

var host = new HostBuilder()
    .ConfigureFunctionsWorkerDefaults(builder =>
    {
        // 2. Add the Middleware to the worker pipeline
        builder.UseArgos(new ArgosFunctionMiddlewareConfig
        {
            Mode = "sync",
            IncludeBody = true,
            ExcludePaths = new List<string> { "/api/health" }
        });
    })
    .ConfigureServices(services =>
    {
        // 1. Configure the Core SDK
        services.AddArgos(options =>
        {
            options.ApiKey = "YOUR_API_KEY";
            options.BaseUrl = "https://api.argossecops.com";
        });
    })
    .Build();

host.Run();
```

### 3. Legacy ASP.NET Web API (`Argos.AspNet`)
For older `.NET Framework` applications using `System.Web`.

```csharp
using Argos;
using Argos.AspNet;
using System.Web.Http;

public static class WebApiConfig
{
    public static void Register(HttpConfiguration config)
    {
        // 1. Initialize the client
        var argosConfig = new ArgosConfig 
        { 
            ApiKey = "YOUR_API_KEY",
            BaseUrl = "https://api.argossecops.com"
        };
        var client = new ArgosClient(argosConfig);
        client.InitializeAsync().Wait();

        // 2. Register the Message Handler
        config.MessageHandlers.Add(new ArgosMessageHandler(client, new ArgosMessageHandlerConfig
        {
            Mode = "async",
            IncludeBody = true
        }));

        // Other Web API configuration...
    }
}
```

---

## ⚙️ Configuration Options

When calling `builder.Services.AddArgos(options => ...)`, you can configure the following behavior:

| Option | Default | Description |
| :--- | :--- | :--- |
| `ApiKey` | `Required` | Your Argos API key |
| `BaseUrl` | `https://...` | Base URL of the Argos API |
| `Timeout` | `30s` | HTTP request timeout |
| `MaxRetries` | `3` | Maximum retry attempts for failed requests |
| `CircuitBreakerThreshold`| `5` | Failures before suspending requests to prevent app lag |
| `QueueSize` | `1000` | Max events to hold in memory when using `async` mode |
| `FlushInterval` | `5s` | How often to flush the background queue in `async` mode |
| `AutoBlockOnBlock` | `false` | If true, automatically adds malicious IPs to your blocklist |
| `BlocklistCacheTTL` | `60s` | Time-to-live for local blocklist cache |

## 🎮 Demo: Todo apps

Two working demos live in [`todo/`](todo/):

| Demo | Path | Purpose |
|---|---|---|
| **ASP.NET Core** | [`todo/TodoApp.AspNetCore/`](todo/TodoApp.AspNetCore/) | Minimal API + Argos middleware |
| **Azure Functions** | [`todo/TodoApp.AzureFunctions/`](todo/TodoApp.AzureFunctions/) | Isolated-worker Function with Argos |

### Run the ASP.NET Core demo

```bash
cd todo/TodoApp.AspNetCore
ARGOS_API_KEY=your_key dotnet run
```

Then open [http://localhost:3001](http://localhost:3001) and try:

| Input | Expected |
|---|---|
| `Buy milk` | ✅ Saved |
| `<script>alert('xss')</script>` | 🚫 Blocked with `403` and `X-Argos-Verdict: BLOCK` |
| `'; DROP TABLE users; --` | 🚫 Blocked |

### Run the Azure Functions demo

```bash
cd todo/TodoApp.AzureFunctions
ARGOS_API_KEY=your_key func start
```

### Argos admin endpoints (dev only)

```bash
# OpenAPI spec validator status
curl http://localhost:3001/api/argos/spec-status

# Manually run a spec validation
curl -X POST http://localhost:3001/api/argos/validate \
  -H "content-type: application/json" \
  -d '{"method":"POST","path":"/api/todos","body":"{\"text\":\"hi\"}"}'
```

### 🧠 OpenAPI Spec Validation

The SDK fetches your OpenAPI document from `/api/v1/spec` on startup and
caches it for 1 hour. Every outbound `IngestAsync()` call is validated
locally against the spec; the result is attached to the event's metadata
under `sdk_validation`.

Violation taxonomy (matches all other Argos SDKs):

| `Type` | Severity | When |
|---|---|---|
| `UNKNOWN_ROUTE` | 80 | No path in the spec matches `method + path` |
| `MISSING_PARAM` | 60 | Required parameter missing |
| `INVALID_BODY` | 50 | Body is not valid JSON |
| `TYPE_MISMATCH` | 30 | Path/query param type check fails |

Validation **never blocks** ingestion — any error during fetch/parse/validate
is logged and the event is sent unmodified.

---

## 🛠 Manual SDK Usage

If you need to bypass middleware and interact with the Argos API directly, inject `IArgosClient` into your classes:

```csharp
public class MyService
{
    private readonly IArgosClient _argos;

    public MyService(IArgosClient argos)
    {
        _argos = argos;
    }

    public async Task CheckUserSecurityAsync(string userId)
    {
        // Check if user is blocked
        var status = await _argos.IsUserBlockedAsync(userId);
        if (status.Blocked)
        {
            throw new UnauthorizedAccessException(status.Reason);
        }

        // Manually block an IP
        await _argos.BlockIpAsync("192.168.1.1", "env_id", "Spamming the system");
    }
}
```
