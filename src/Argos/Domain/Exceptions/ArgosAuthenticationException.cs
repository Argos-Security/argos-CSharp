namespace Argos.Exceptions;

public class ArgosAuthenticationException : ArgosException
{
    public ArgosAuthenticationException(string message, int? statusCode = null, string? responseBody = null)
        : base(message, statusCode, responseBody) { }
}
