using System.Threading;
using System.Threading.Tasks;

namespace Argos.Ports.Outbound;

/// <summary>
/// Outbound port: where the SDK gets the OpenAPI document from.
/// The default adapter fetches it from <c>GET /api/v1/spec</c>;
/// alternatives can serve it from a local file or in-memory string for tests.
/// </summary>
public interface ISpecSource
{
    /// <summary>
    /// Fetch the raw OpenAPI document. Implementations should return
    /// <c>null</c> (rather than throw) when the document is unavailable —
    /// callers will treat the validator as inactive.
    /// </summary>
    Task<string?> FetchAsync(CancellationToken cancellationToken = default);
}
