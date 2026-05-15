using System.Collections.Generic;
using Argos.Exceptions;

namespace Argos.Validation;

public static class MetadataValidator
{
    public static void Validate(Dictionary<string, string>? metadata)
    {
        if (metadata == null) return;

        foreach (var key in metadata.Keys)
        {
            if (key.Contains("."))
            {
                throw new ArgosValidationException($"Metadata key '{key}' contains a dot. Dots are not allowed in metadata keys.");
            }
        }
    }
}
