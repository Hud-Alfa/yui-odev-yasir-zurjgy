using System.Buffers.Text;
using System.ComponentModel.DataAnnotations;

namespace PaySync.Infrastructure.Identity;

/// <summary>
/// HMAC keys by ID. New values use the active key; the others only check older values. Keys
/// are secrets, so they come from the environment and never from appsettings.json.
/// </summary>
internal abstract class SecretKeys : IValidatableObject
{
    private const int MinKeyBytes = 32;

    // Stored next to each value, in a varchar(32).
    [Required]
    [StringLength(32)]
    public string ActiveId { get; set; } = "";

    /// <summary>Base64.</summary>
    public Dictionary<string, string> Keys { get; set; } = [];

    /// <summary>Returns null if the key is not configured.</summary>
    public byte[]? Find(string id) => Keys.TryGetValue(id, out var key) ? Convert.FromBase64String(key) : null;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // The message must never contain a key.
        if (!Keys.ContainsKey(ActiveId)
            || Keys.Values.Any(key => !Base64.IsValid(key, out var bytes) || bytes < MinKeyBytes))
        {
            yield return new ValidationResult(
                $"{GetType().Name}:Keys must have an entry for ActiveId, and every entry must be Base64 "
                + $"for at least {MinKeyBytes} random bytes.",
                [nameof(Keys)]);
        }
    }
}

internal sealed class CodeKeys : SecretKeys;

internal sealed class PinKeys : SecretKeys;
