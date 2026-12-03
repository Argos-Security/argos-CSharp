using System;
using System.Net.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Argos;

namespace Argos.AzureFunctions;

public static class ArgosFunctionMiddlewareExtensions
{
    public static IServiceCollection AddArgos(this IServiceCollection services, Action<ArgosConfig> configureOptions)
    {
        if (services == null) throw new ArgumentNullException(nameof(services));
        if (configureOptions == null) throw new ArgumentNullException(nameof(configureOptions));

        var config = new ArgosConfig();
        configureOptions(config);
        if (string.IsNullOrWhiteSpace(config.ApiKey))
            throw new ArgumentException("Argos ApiKey is required.", nameof(configureOptions));

        services.AddSingleton(config);
        services.AddHttpClient("argos");
        services.AddSingleton<IArgosClient>(sp =>
        {
            var factory = sp.GetRequiredService<IHttpClientFactory>();
            return new ArgosClient(config, factory.CreateClient("argos"));
        });

        return services;
    }

    public static IFunctionsWorkerApplicationBuilder UseArgos(this IFunctionsWorkerApplicationBuilder builder, ArgosFunctionMiddlewareConfig? config = null)
    {
        builder.Services.AddSingleton(config ?? new ArgosFunctionMiddlewareConfig());
        builder.UseMiddleware<ArgosFunctionMiddleware>();
        return builder;
    }
}
