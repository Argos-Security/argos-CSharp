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
        var apiKey = Environment.GetEnvironmentVariable("argus_env_f52569707c0778c53a85203022e59a95") ?? "argus_env_b814279536d6fe631e94105ec008adee";
        services.AddArgos(options =>
        {
            options.ApiKey = apiKey;
            options.BaseUrl = "https://api.argossecops.com";
            options.AutoBlockOnBlock = true;
        });
    })
    .Build();

host.Run();
