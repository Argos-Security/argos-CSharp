namespace Argos.Ports.Outbound;

/// <summary>
/// Raw transport response — bytes + status only. The application layer
/// is responsible for deserializing into typed models.
/// </summary>
public sealed class TransportResponse
{
    public int    StatusCode { get; }
    public string Body       { get; }
    public double? RetryAfterSeconds { get; }

    public bool   IsSuccess  => StatusCode >= 200 && StatusCode < 300;

    public TransportResponse(int statusCode, string body, double? retryAfterSeconds = null)
    {
        StatusCode        = statusCode;
        Body              = body ?? string.Empty;
        RetryAfterSeconds = retryAfterSeconds;
    }
}
