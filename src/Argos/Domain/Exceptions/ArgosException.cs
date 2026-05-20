using System;

namespace Argos.Exceptions;

public class ArgosException : Exception
{
    public int? StatusCode { get; }
    public string? ResponseBody { get; }

    public ArgosException(
        string message,
        int? statusCode = null,
        string? responseBody = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        ResponseBody = responseBody;
    }
}
