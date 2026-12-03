using System;
using System.Net.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Argos;

namespace Argos.AspNetCore;

public static class ArgosMiddlewareExtensions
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

    public static IApplicationBuilder UseArgos(this IApplicationBuilder builder, ArgosMiddlewareConfig? config = null)
    {
        return builder.UseMiddleware<ArgosMiddleware>(config ?? new ArgosMiddlewareConfig());
    }
}
