using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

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
        IDictionary<string, string>? query = null,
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

        var match = matched.Pattern.Match(path ?? "");
        var pathValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var templateNames = Regex.Matches(matched.Template, "\\{([^}]+)\\}");
        for (int i = 0; i < templateNames.Count && i + 1 < match.Groups.Count; i++)
            pathValues[templateNames[i].Groups[1].Value] = Uri.UnescapeDataString(match.Groups[i + 1].Value);

        ValidateParameters(operation, pathValues, query, headers, violations);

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

    private static void ValidateParameters(
        JsonElement operation,
        IDictionary<string, string> pathValues,
        IDictionary<string, string>? query,
        IDictionary<string, string>? headers,
        List<SpecValidationViolation> violations)
    {
        if (operation.ValueKind != JsonValueKind.Object ||
            !operation.TryGetProperty("parameters", out var parameters) ||
            parameters.ValueKind != JsonValueKind.Array)
            return;

        foreach (var parameter in parameters.EnumerateArray())
        {
            if (parameter.ValueKind != JsonValueKind.Object) continue;
            if (!parameter.TryGetProperty("name", out var nameEl)) continue;
            var name = nameEl.GetString();
            if (string.IsNullOrEmpty(name)) continue;

            var location = parameter.TryGetProperty("in", out var inEl)
                ? inEl.GetString() ?? ""
                : "";
            var required = location.Equals("path", StringComparison.OrdinalIgnoreCase) ||
                           (parameter.TryGetProperty("required", out var reqEl) &&
                            reqEl.ValueKind == JsonValueKind.True);

            var value = ResolveValue(location, name!, pathValues, query, headers);
            if (string.IsNullOrEmpty(value))
            {
                if (required)
                {
                    violations.Add(new SpecValidationViolation
                    {
                        Type = "MISSING_PARAM",
                        Field = name,
                        Message = $"Required {location} parameter '{name}' is missing",
                        Severity = 60,
                    });
                }
                continue;
            }

            var type = GetSchemaType(parameter);
            if (type != null && !MatchesType(value!, type))
            {
                violations.Add(new SpecValidationViolation
                {
                    Type = "TYPE_MISMATCH",
                    Field = name,
                    Message = $"Parameter '{name}' is not a valid {type}",
                    Severity = 30,
                });
            }
        }
    }

    private static string? ResolveValue(
        string location,
        string name,
        IDictionary<string, string> pathValues,
        IDictionary<string, string>? query,
        IDictionary<string, string>? headers)
    {
        if (location.Equals("path", StringComparison.OrdinalIgnoreCase))
            return pathValues.TryGetValue(name, out var p) ? p : null;
        if (location.Equals("query", StringComparison.OrdinalIgnoreCase))
            return query != null && query.TryGetValue(name, out var q) ? q : null;
        if (location.Equals("header", StringComparison.OrdinalIgnoreCase))
            return headers != null && headers.TryGetValue(name, out var h) ? h : null;
        return null;
    }

    private static string? GetSchemaType(JsonElement parameter)
    {
        if (parameter.TryGetProperty("schema", out var schema) &&
            schema.ValueKind == JsonValueKind.Object &&
            schema.TryGetProperty("type", out var schemaType))
            return schemaType.GetString();
        if (parameter.TryGetProperty("type", out var directType))
            return directType.GetString();
        return null;
    }

    private static bool MatchesType(string value, string type) =>
        type.ToLowerInvariant() switch
        {
            "integer" => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
            "number" => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
            "boolean" => bool.TryParse(value, out _),
            _ => true,
        };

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
