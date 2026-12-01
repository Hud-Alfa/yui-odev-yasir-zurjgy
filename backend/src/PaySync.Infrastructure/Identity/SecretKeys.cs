using System.Buffers.Text;
using System.ComponentModel.DataAnnotations;

namespace PaySync.Infrastructure.Identity;

// ID'ye göre HMAC anahtarları. Yeni değerler aktif anahtarı kullanır, diğerleri yalnızca eski
// değerleri kontrol eder. Anahtarlar secret olduğundan ortamdan gelir, appsettings.json'dan asla.
internal abstract class SecretKeys : IValidatableObject
{
    private const int MinKeyBytes = 32;

    [Required]
    [StringLength(32)]
    public string ActiveId { get; set; } = "";

    public Dictionary<string, string> Keys { get; set; } = [];

    public byte[]? Find(string id) => Keys.TryGetValue(id, out var key) ? Convert.FromBase64String(key) : null;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Keys.ContainsKey(ActiveId)
            || Keys.Values.Any(key => !Base64.IsValid(key, out var bytes) || bytes < MinKeyBytes))
        {
            // Mesaj anahtarı asla içermemeli.
            yield return new ValidationResult(
                $"{GetType().Name}:Keys must have an entry for ActiveId, and every entry must be Base64 "
                + $"for at least {MinKeyBytes} random bytes.",
                [nameof(Keys)]);
        }
    }
}

internal sealed class CodeKeys : SecretKeys;

internal sealed class PinKeys : SecretKeys;
