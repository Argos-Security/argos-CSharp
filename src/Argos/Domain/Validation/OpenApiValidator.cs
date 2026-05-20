using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Argos.Validation;

/// <summary>
/// Pure validator: given a parsed <see cref="OpenApiSpec"/> and a request
/// (method/path/body/headers/query), produce a <see cref="SpecValidationResult"/>.
/// No I/O, no caching — composed with a spec source by the application layer.
/// </summary>
public static class OpenApiValidator
{
    public static SpecValidationResult Validate(
        OpenApiSpec spec,
        string method,
        string path,
        IDictionary<string, string>? headers = null,
        IDictionary<string, string>? query   = null,
        string? body = null)
    {
        var normalizedMethod = (method ?? "").ToLowerInvariant();

        OpenApiSpec.CompiledPath? matched = null;
        foreach (var cp in spec.Paths)
        {
            if (cp.Pattern.IsMatch(path ?? ""))
            {
                matched = cp;
                break;
            }
        }

        if (matched == null)
        {
            return new SpecValidationResult
            {
                Valid = false,
                RouteMatched = false,
                Violations = new List<SpecValidationViolation>
                {
                    new() { Type = "UNKNOWN_ROUTE", Message = "No route matched in spec", Severity = 80 },
                },
            };
        }

        if (!matched.Operations.TryGetValue(normalizedMethod, out var operation))
        {
            return new SpecValidationResult
            {
                Valid = false,
                RouteMatched = true,
                MatchedPath = matched.Template,
                Violations = new List<SpecValidationViolation>
                {
                    new()
                    {
                        Type = "UNKNOWN_ROUTE",
                        Message = $"Method {(method ?? "").ToUpperInvariant()} not allowed for {matched.Template}",
                        Severity = 80,
                    },
                },
            };
        }

        var violations = new List<SpecValidationViolation>();

        if (HasJsonBody(operation) && !string.IsNullOrEmpty(body))
        {
            try
            {
                using var _ = JsonDocument.Parse(body!);
            }
            catch (JsonException e)
            {
                violations.Add(new SpecValidationViolation
                {
                    Type = "INVALID_BODY",
                    Message = $"Body is not valid JSON: {e.Message}",
                    Severity = 50,
                });
            }
        }

        return new SpecValidationResult
        {
            Valid = violations.Count == 0,
            RouteMatched = true,
            MatchedPath = matched.Template,
            Violations = violations,
        };
    }

    private static bool HasJsonBody(JsonElement operation)
    {
        return operation.ValueKind == JsonValueKind.Object &&
               operation.TryGetProperty("requestBody", out var reqBody) &&
               reqBody.ValueKind == JsonValueKind.Object &&
               reqBody.TryGetProperty("content", out var content) &&
               content.ValueKind == JsonValueKind.Object &&
               content.TryGetProperty("application/json", out _);
    }
}
