using System.Buffers.Text;
using System.ComponentModel.DataAnnotations;
using Microsoft.IdentityModel.Tokens;

namespace PaySync.Api.Auth;

public sealed class JwtOptions : IValidatableObject
{
    private const int MinKeyBytes = 32;

    [Required]
    public string Issuer { get; set; } = "";

    [Required]
    public string Audience { get; set; } = "";

    [Range(1, 120)]
    public int LifetimeMinutes { get; set; } = 30;

    /// <summary>Base64. A secret, so it comes from the environment and never from appsettings.json.</summary>
    public string SigningKey { get; set; } = "";

    public SymmetricSecurityKey CreateKey() => new(Convert.FromBase64String(SigningKey));

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // The message must never contain the key.
        if (!Base64.IsValid(SigningKey, out var bytes) || bytes < MinKeyBytes)
        {
            yield return new ValidationResult(
                $"Jwt:SigningKey must be Base64 for at least {MinKeyBytes} random bytes.", [nameof(SigningKey)]);
        }
    }
}
