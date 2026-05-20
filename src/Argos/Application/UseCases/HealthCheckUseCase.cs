using System.Net.Http;
using System.Threading.Tasks;
using Argos.Ports.Outbound;

namespace Argos.Application.UseCases;

public class HealthCheckUseCase
{
    private readonly IArgosTransport _transport;

    public HealthCheckUseCase(IArgosTransport transport) => _transport = transport;

    public async Task<bool> ExecuteAsync()
    {
        try
        {
            var res = await _transport.SendAsync(new TransportRequest(HttpMethod.Get, "/health"));
            return res.IsSuccess;
        }
        catch { return false; }
    }
}
