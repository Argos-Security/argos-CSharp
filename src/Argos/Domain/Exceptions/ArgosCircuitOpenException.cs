namespace Argos.Exceptions;

public class ArgosCircuitOpenException : ArgosException
{
    public ArgosCircuitOpenException(string message = "Circuit breaker is open. Too many recent failures.")
        : base(message) { }
}
