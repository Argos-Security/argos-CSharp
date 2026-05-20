namespace Argos.Validation;

public class SpecValidationViolation
{
    public string  Type     { get; set; } = "";
    public string? Field    { get; set; }
    public string  Message  { get; set; } = "";
    public int     Severity { get; set; }
}
