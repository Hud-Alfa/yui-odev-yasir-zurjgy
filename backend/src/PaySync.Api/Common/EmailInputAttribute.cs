using System.ComponentModel.DataAnnotations;

namespace PaySync.Api.Common;

/// <summary>For an email that is only looked up, so any address that could be stored is fine.</summary>
internal sealed class EmailInputAttribute : RegularExpressionAttribute
{
    // PostgreSQL text cannot hold a NUL character, and .NET cannot normalize U+FFFE.
    public EmailInputAttribute()
        : base(@"[^\p{Cc}\uFFFE]+") =>
        ErrorMessage = "The email contains a character that is not allowed.";
}
