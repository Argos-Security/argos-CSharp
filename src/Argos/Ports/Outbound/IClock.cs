using System;

namespace Argos.Ports.Outbound;

/// <summary>
/// Outbound port for time. Lets tests advance "now" without
/// resorting to <c>Thread.Sleep</c>.
/// </summary>
public interface IClock
{
    DateTime UtcNow { get; }
}
