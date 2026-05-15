using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Argos;

namespace Argos.AspNetCore;

public static class ArgosMiddlewareExtensions
{
    public static IServiceCollection AddArgos(this IServiceCollection services, Action<ArgosConfig> configureOptions)
    {
        var config = new ArgosConfig();
        configureOptions(config);
        
        services.AddSingleton(config);
        services.AddHttpClient<IArgosClient, ArgosClient>();
        
        return services;
    }

    public static IApplicationBuilder UseArgos(this IApplicationBuilder builder, ArgosMiddlewareConfig? config = null)
    {
        return builder.UseMiddleware<ArgosMiddleware>(config ?? new ArgosMiddlewareConfig());
    }
}
