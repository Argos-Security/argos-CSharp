using System;
using System.Net.Http;
using System.Threading.Tasks;
using Argos.Models;
using Argos.Ports.Outbound;

namespace Argos.Application.UseCases;

public class GetDecisionUseCase
{
    private readonly IArgosTransport _transport;

    public GetDecisionUseCase(IArgosTransport transport) => _transport = transport;

    public async Task<Decision> ExecuteAsync(string eventId)
    {
        var res = await _transport.SendAsync(new TransportRequest(
            HttpMethod.Get,
            $"/api/v1/events/{Uri.EscapeDataString(eventId)}/decision"));
        return ResponseInterpreter.Interpret<Decision>(res);
    }
}
