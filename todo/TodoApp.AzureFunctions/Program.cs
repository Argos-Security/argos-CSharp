using System;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Argos.AzureFunctions;

var host = new HostBuilder()
    .ConfigureFunctionsWorkerDefaults(builder =>
    {
        builder.UseArgos(new ArgosFunctionMiddlewareConfig
        {
            Mode = "sync",
            IncludeHeaders = true,
            IncludeBody = true,
            ExcludePaths = new System.Collections.Generic.List<string> { "/api/health" }
        });
    })
    .ConfigureServices(services =>
    {
        var apiKey = Environment.GetEnvironmentVariable("ARGOS_API_KEY") ?? "argus_env_b814279536d6fe631e94105ec008adee";
        services.AddArgos(options =>
        {
            options.ApiKey = apiKey;
            options.BaseUrl = "http://localhost:7656";
            options.AutoBlockOnBlock = true;
        });
    })
    .Build();

host.Run();
