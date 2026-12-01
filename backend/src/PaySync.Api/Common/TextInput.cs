using System.ComponentModel.DataAnnotations;

namespace PaySync.Api.Common;

internal static class TextInput
{
    /// <summary>PostgreSQL text ve jsonb NUL karakteri taşıyamaz.</summary>
    public const string NoControlCharacters = @"\P{Cc}+";
}

public class ReasonRequest
{
    [Required]
    [StringLength(500)]
    [RegularExpression(TextInput.NoControlCharacters)]
    public string Reason { get; init; } = "";
}
