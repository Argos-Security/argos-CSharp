using System;

namespace Argos.Exceptions;

public class ArgosException : Exception
{
    public int? StatusCode { get; }
    public string? ResponseBody { get; }

    public ArgosException(string message, int? statusCode = null, string? responseBody = null, Exception? innerException = null) 
        : base(message, innerException)
    {
        StatusCode = statusCode;
        ResponseBody = responseBody;
    }
}

public class ArgosAuthenticationException : ArgosException
{
    public ArgosAuthenticationException(string message, int? statusCode = null, string? responseBody = null) 
        : base(message, statusCode, responseBody) { }
}

public class ArgosRateLimitException : ArgosException
{
    public double RetryAfter { get; }

    public ArgosRateLimitException(string message, int? statusCode = null, string? responseBody = null, double retryAfter = 60.0) 
        : base(message, statusCode, responseBody)
    {
        RetryAfter = retryAfter;
    }
}

public class ArgosCircuitOpenException : ArgosException
{
    public ArgosCircuitOpenException(string message = "Circuit breaker is open. Too many recent failures.") 
        : base(message) { }
}

public class ArgosTimeoutException : ArgosException
{
    public ArgosTimeoutException(string message) : base(message) { }
}

public class ArgosValidationException : ArgosException
{
    public ArgosValidationException(string message) : base(message) { }
}
