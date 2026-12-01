using System.Security.Cryptography;
using PaySync.Domain.Common;

namespace PaySync.Domain.Payments;

/// <summary>
/// Fingerprint of what a payment does. It has no key, so it proves neither who made the
/// request nor that a stored row is authentic.
/// </summary>
public static class PaymentHash
{
    /// <summary>Stored next to each hash. Another format needs another version.</summary>
    public const short Version = 1;

    /// <remarks>
    /// Expects a description from <see cref="PaymentRules.TryNormalizeDescription"/>. It is not
    /// normalized again, so a hash computed from a stored row covers the exact stored text.
    /// </remarks>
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
