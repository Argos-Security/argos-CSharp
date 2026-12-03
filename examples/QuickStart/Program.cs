using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Argos;

var apiKey = Environment.GetEnvironmentVariable("ARGOS_API_KEY") ?? "demo-key";
var baseUrl = Environment.GetEnvironmentVariable("ARGOS_BASE_URL") ?? "https://api.argossecops.com";
var environmentId = Environment.GetEnvironmentVariable("ARGOS_ENVIRONMENT_ID")
                    ?? "11111111-1111-1111-1111-111111111111";

using var client = new ArgosClient(new ArgosConfig
{
    ApiKey = apiKey,
    BaseUrl = baseUrl,
    EnvironmentId = environmentId,
    Timeout = TimeSpan.FromSeconds(10),
    MaxRetries = 2,
    RetryJitter = false,
});

var evt = await client.IngestAsync(
    new Dictionary<string, object>
    {
        ["event_type"] = "login",   // mapped to event.type
        ["user_id"] = "user123",    // mapped to actor.user_id
        ["status"] = "success",
    },
    new Dictionary<string, string>
    {
        ["externalID"] = "user123",
        ["client_ip"] = "203.0.113.10", // required -> actor.ip
    });

Console.WriteLine($"event_id     = {evt.Id}");
Console.WriteLine($"verdict      = {evt.GetVerdict()}");
Console.WriteLine($"reason       = {evt.Decision?.Reason}");
Console.WriteLine($"anomaly_score= {evt.AnomalyScore}");
Console.WriteLine($"environment  = {client.Config.EnvironmentId}");
