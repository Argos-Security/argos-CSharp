using System;
using Argos.Ports.Outbound;

namespace Argos.Adapters;

/// <summary>Default <see cref="IClock"/> — wraps <c>DateTime.UtcNow</c>.</summary>
public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();
    public DateTime UtcNow => DateTime.UtcNow;
}
