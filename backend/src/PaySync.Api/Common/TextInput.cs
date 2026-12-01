using System.ComponentModel.DataAnnotations;

namespace PaySync.Api.Common;

internal static class TextInput
{
    /// <summary>PostgreSQL text and jsonb cannot hold a NUL character.</summary>
    public const string NoControlCharacters = @"\P{Cc}+";
}

/// <summary>Why an admin decided something. It goes to the audit log.</summary>
public class ReasonRequest
{
    [Required]
    [StringLength(500)]
    [RegularExpression(TextInput.NoControlCharacters)]
    public string Reason { get; init; } = "";
}
