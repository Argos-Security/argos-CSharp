using System;
using System.Collections.Generic;
using Xunit;
using Argos.Validation;
using Argos.Exceptions;

namespace Argos.Tests;

public class ValidationTests
{
    [Fact]
    public void Validate_NullMetadata_DoesNotThrow()
    {
        var ex = Record.Exception(() => MetadataValidator.Validate(null));
        Assert.Null(ex);
    }

    [Fact]
    public void Validate_ValidMetadata_DoesNotThrow()
    {
        var metadata = new Dictionary<string, string>
        {
            { "user_id", "123" },
            { "client_ip", "1.1.1.1" }
        };
        var ex = Record.Exception(() => MetadataValidator.Validate(metadata));
        Assert.Null(ex);
    }

    [Fact]
    public void Validate_MetadataWithDotKey_ThrowsValidationException()
    {
        var metadata = new Dictionary<string, string>
        {
            { "user.id", "123" }
        };
        
        Assert.Throws<ArgosValidationException>(() => MetadataValidator.Validate(metadata));
    }
}
