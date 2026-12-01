using System.Security.Cryptography;
using PaySync.Domain.Common;

namespace PaySync.Domain.Payments;

// Ödemenin ne yaptığının parmak izi. Anahtarı yok: isteği kimin yaptığını da saklı satırın
// gerçekliğini de kanıtlamaz.
public static class PaymentHash
{
    /// <summary>Her hash'in yanında saklanır; başka biçim başka sürüm ister.</summary>
    public const short Version = 1;

    // Açıklama önce PaymentRules.TryNormalizeDescription'dan geçmeli. Burada yeniden normalize edilmez,
    // böylece saklı satırdan hesaplanan hash saklanan metnin aynısını kapsar.
    public static byte[] Compute(
        TransactionType type,
        Guid userId,
        Guid? sourceAccountId,
        Guid? destinationAccountId,
        decimal amount,
        string currency,
        string? description) =>
        SHA256.HashData(CanonicalEncoding.Encode(
            "payment-v1",
            type.ToString(),
            CanonicalEncoding.Format(userId),
            FormatOptional(sourceAccountId),
            FormatOptional(destinationAccountId),
            CanonicalEncoding.Format(amount),
            currency,
            description));

    private static string? FormatOptional(Guid? id) => id is { } value ? CanonicalEncoding.Format(value) : null;
}
