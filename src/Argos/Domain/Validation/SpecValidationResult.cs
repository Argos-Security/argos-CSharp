using System.Collections.Generic;

namespace Argos.Validation;

public class SpecValidationResult
{
    public bool Valid        { get; set; } = true;
    public bool RouteMatched { get; set; }
    public string? MatchedPath { get; set; }
    public List<SpecValidationViolation> Violations { get; set; } = new();
}
