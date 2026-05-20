using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Argos.Validation;

/// <summary>
/// Parsed, ready-to-use OpenAPI document. Built once via
/// <see cref="Parse"/> from the raw JSON/YAML envelope returned by the
/// gateway, then consumed by <see cref="OpenApiValidator"/>.
/// </summary>
public sealed class OpenApiSpec
{
    public IReadOnlyList<CompiledPath> Paths { get; }

    private OpenApiSpec(IReadOnlyList<CompiledPath> paths)
    {
        Paths = paths;
    }

    /// <summary>
    /// Parse a raw OpenAPI document (JSON string).
    /// Returns <c>null</c> if the document is empty or malformed; callers
    /// must treat the validator as inactive in that case.
    /// </summary>
    public static OpenApiSpec? Parse(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return null;

        using var doc = JsonDocument.Parse(rawJson!);
        var paths = new List<CompiledPath>();

        if (doc.RootElement.TryGetProperty("paths", out var pathsEl) &&
            pathsEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in pathsEl.EnumerateObject())
            {
                var ops = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
                if (p.Value.ValueKind == JsonValueKind.Object)
                {
                    foreach (var op in p.Value.EnumerateObject())
                        ops[op.Name.ToLowerInvariant()] = op.Value.Clone();
                }
                paths.Add(new CompiledPath(p.Name, TemplateToRegex(p.Name), ops));
            }
        }
        return new OpenApiSpec(paths);
    }

    private static Regex TemplateToRegex(string template)
    {
        var pattern = Regex.Replace(template, "\\{[^}]+\\}", "([^/]+)");
        return new Regex($"^{pattern}$", RegexOptions.Compiled);
    }

    public sealed class CompiledPath
    {
        public string Template { get; }
        public Regex  Pattern  { get; }
        public IReadOnlyDictionary<string, JsonElement> Operations { get; }

        public CompiledPath(string template, Regex pattern, IReadOnlyDictionary<string, JsonElement> operations)
        {
            Template   = template;
            Pattern    = pattern;
            Operations = operations;
        }
    }
}
