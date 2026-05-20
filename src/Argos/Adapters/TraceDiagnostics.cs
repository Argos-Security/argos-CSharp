using System.Diagnostics;
using Argos.Ports.Outbound;

namespace Argos.Adapters;

/// <summary>
/// Default <see cref="IDiagnostics"/> — writes to
/// <see cref="System.Diagnostics.Debug"/>. Host apps can swap in a
/// Microsoft.Extensions.Logging adapter without touching the SDK.
/// </summary>
public sealed class TraceDiagnostics : IDiagnostics
{
    public static readonly TraceDiagnostics Instance = new();
    public void Info(string m)  => Debug.WriteLine(m);
    public void Warn(string m)  => Debug.WriteLine(m);
    public void Error(string m) => Debug.WriteLine(m);
}
