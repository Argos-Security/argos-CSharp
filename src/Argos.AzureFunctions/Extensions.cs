using System;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Argos;

namespace Argos.AzureFunctions;

public static class ArgosFunctionMiddlewareExtensions
{
    public static IServiceCollection AddArgos(this IServiceCollection services, Action<ArgosConfig> configureOptions)
    {
        var config = new ArgosConfig();
        configureOptions(config);
        
        services.AddSingleton(config);
        services.AddHttpClient<IArgosClient, ArgosClient>();
        
        return services;
    }

    public static IFunctionsWorkerApplicationBuilder UseArgos(this IFunctionsWorkerApplicationBuilder builder, ArgosFunctionMiddlewareConfig? config = null)
    {
        builder.Services.AddSingleton(config ?? new ArgosFunctionMiddlewareConfig());
        builder.UseMiddleware<ArgosFunctionMiddleware>();
        return builder;
    }
}
