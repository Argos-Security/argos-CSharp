using System.Threading;
using System.Threading.Tasks;

namespace Argos.Ports.Outbound;

/// <summary>
/// Outbound port: how the application layer talks to the Argos gateway.
/// The default adapter is <c>Argos.Adapters.Http.HttpArgosTransport</c>;
/// alternative adapters (in-memory, gRPC, …) can be plugged in for tests.
/// </summary>
public interface IArgosTransport
{
    Task<TransportResponse> SendAsync(TransportRequest request, CancellationToken cancellationToken = default);
}
