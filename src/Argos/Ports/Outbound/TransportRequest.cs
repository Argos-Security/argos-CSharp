using System.Collections.Generic;
using System.Net.Http;

namespace Argos.Ports.Outbound;

/// <summary>
/// Request envelope handed to an <see cref="IArgosTransport"/>.
/// Carries everything the transport needs to construct an HTTP call
/// — but is itself I/O-agnostic.
/// </summary>
public sealed class TransportRequest
{
    public HttpMethod Method   { get; }
    public string     Endpoint { get; }
    public object?    Body     { get; }
    public IReadOnlyDictionary<string, string>? ExtraHeaders { get; }

    public TransportRequest(
        HttpMethod method,
        string endpoint,
        object? body = null,
        IReadOnlyDictionary<string, string>? extraHeaders = null)
    {
        Method       = method;
        Endpoint     = endpoint;
        Body         = body;
        ExtraHeaders = extraHeaders;
    }
}
