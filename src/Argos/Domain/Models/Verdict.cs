using System;

namespace Argos.Models;

/// <summary>
/// Normalized verdict returned by the Argos gateway.
/// </summary>
public static class Verdict
{
    public const string Allow = "ALLOW";
    public const string Block = "BLOCK";
    public const string Flag = "FLAG";

    public static bool IsBlock(string? raw) =>
        !string.IsNullOrEmpty(raw) && Block.Equals(raw, StringComparison.OrdinalIgnoreCase);
}
