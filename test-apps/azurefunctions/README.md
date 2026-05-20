# Azure Functions — wiring example

Azure Functions requires the **Azure Functions Core Tools** (`func`) and a
specific project layout (`host.json`, `local.settings.json`, `Program.cs`).
This folder shows the canonical wiring you'd put in a real isolated-worker
function project:

```csharp
// Program.cs
using Argos;
using Argos.AzureFunctions;
using Microsoft.Extensions.Hosting;

var host = new HostBuilder()
    .ConfigureFunctionsWorkerDefaults(builder =>
    {
        builder.UseArgos(new ArgosFunctionMiddlewareConfig
        {
            Mode = "sync",
            IncludeBody = true,
            ExcludePaths = new List<string> { "/api/health" }
        });
    })
    .ConfigureServices(services =>
    {
        services.AddArgos(o =>
        {
            o.ApiKey = Environment.GetEnvironmentVariable("ARGOS_API_KEY");
        });
    })
    .Build();

host.Run();
```

## To smoke-test against a real Azure Functions project

```bash
func init my-app --worker-runtime dotnet-isolated
cd my-app
dotnet add reference /path/to/sdk/argos-c#/src/Argos/Argos.csproj
dotnet add reference /path/to/sdk/argos-c#/src/Argos.AzureFunctions/Argos.AzureFunctions.csproj
# replace Program.cs with the snippet above
func start
```

The `Argos.AzureFunctions` package is referenced from
[`sdk/argos-c#/src/Argos.AzureFunctions/`](../../../argos-c#/src/Argos.AzureFunctions/).
