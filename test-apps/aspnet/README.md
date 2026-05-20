# ASP.NET Web API (legacy / .NET Framework) — wiring example

`Argos.AspNet` targets the legacy `System.Web` stack (.NET Framework 4.6+,
IIS-hosted). It cannot be built or run on a Linux dev container without
Mono / .NET Framework support.

The canonical wiring goes in `App_Start/WebApiConfig.cs`:

```csharp
using Argos;
using Argos.AspNet;
using System.Web.Http;

public static class WebApiConfig
{
    public static void Register(HttpConfiguration config)
    {
        var argosConfig = new ArgosConfig
        {
            ApiKey = ConfigurationManager.AppSettings["ARGOS_API_KEY"]
        };
        var client = new ArgosClient(argosConfig);
        client.InitializeAsync().Wait();

        config.MessageHandlers.Add(new ArgosMessageHandler(client, new ArgosMessageHandlerConfig
        {
            Mode = "sync",
            IncludeBody = true
        }));

        // ... your other Web API configuration
    }
}
```

The package source is at
[`sdk/argos-c#/src/Argos.AspNet/`](../../../argos-c#/src/Argos.AspNet/).
