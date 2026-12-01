using PaySync.Domain.Common;

namespace PaySync.Domain.Payments;

public static class PaymentRules
{
    public const int MaxDescriptionLength = 140;

    public static bool IsValidAmount(decimal amount) => amount > 0 && Money.IsValid(amount);

    public static bool AreValidAccounts(TransactionType type, Guid? sourceAccountId, Guid? destinationAccountId) =>
        type switch
        {
            TransactionType.Deposit => sourceAccountId is null && destinationAccountId is not null,
            TransactionType.Withdrawal => sourceAccountId is not null && destinationAccountId is null,
            TransactionType.Transfer => sourceAccountId is not null && destinationAccountId is not null
                && sourceAccountId != destinationAccountId,
            _ => false,
        };

    // Açıklamayı kırpar ve NFC uygular; geriye bir şey kalmazsa null olur.
    // Sonuç çok uzunsa veya metin geçerli UTF-16 değilse false döner.
    public static bool TryNormalizeDescription(string? description, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(description))
        {
            return true;
        }

        string text;
        try
        {
            text = description.Trim().Normalize();
        }
        catch (ArgumentException)
        {
            return false;
        }

        // NFC'den sonra kontrol edilir; NFC metni uzatabilir.
        if (text.Length > MaxDescriptionLength)
        {
            return false;
        }

        normalized = text;
        return true;
    }
}
