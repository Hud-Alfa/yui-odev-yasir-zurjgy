using System.ComponentModel.DataAnnotations;

namespace PaySync.Api.Common;

internal sealed class EmailInputAttribute : RegularExpressionAttribute
{
    // PostgreSQL text NUL karakteri taşıyamaz, .NET de U+FFFE'yi normalize edemez.
    public EmailInputAttribute()
        : base(@"[^\p{Cc}\uFFFE]+") =>
        ErrorMessage = "The email contains a character that is not allowed.";
}
