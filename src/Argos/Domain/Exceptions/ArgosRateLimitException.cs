namespace Argos.Exceptions;

public class ArgosRateLimitException : ArgosException
{
    public double RetryAfter { get; }

    public ArgosRateLimitException(
        string message,
        int? statusCode = null,
        string? responseBody = null,
        double retryAfter = 60.0)
        : base(message, statusCode, responseBody)
    {
        RetryAfter = retryAfter;
    }
}
