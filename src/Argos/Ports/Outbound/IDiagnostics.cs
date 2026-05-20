namespace Argos.Ports.Outbound;

/// <summary>
/// Outbound port for diagnostics. SDK never references
/// <c>System.Diagnostics.Debug</c> or <c>Microsoft.Extensions.Logging</c>
/// directly — host apps can plug their preferred logger.
/// </summary>
public interface IDiagnostics
{
    void Info(string message);
    void Warn(string message);
    void Error(string message);
}
