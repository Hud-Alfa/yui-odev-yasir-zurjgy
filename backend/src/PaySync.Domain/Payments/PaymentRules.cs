using PaySync.Domain.Common;

namespace PaySync.Domain.Payments;

public static class PaymentRules
{
    public const int MaxDescriptionLength = 140;

    public static bool IsValidAmount(decimal amount) => amount > 0 && Money.IsValid(amount);

    /// <summary>The other side of a deposit or withdrawal is the system account, which is not named.</summary>
    public static bool AreValidAccounts(TransactionType type, Guid? sourceAccountId, Guid? destinationAccountId) =>
        type switch
        {
            TransactionType.Deposit => sourceAccountId is null && destinationAccountId is not null,
            TransactionType.Withdrawal => sourceAccountId is not null && destinationAccountId is null,
            TransactionType.Transfer => sourceAccountId is not null && destinationAccountId is not null
                && sourceAccountId != destinationAccountId,
            _ => false,
        };

    /// <summary>
    /// Trims the description and applies NFC. Nothing left becomes null. Returns false if the
    /// result is too long or the text is not valid UTF-16.
    /// </summary>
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

        // Checked after NFC, which can make the text longer.
        if (text.Length > MaxDescriptionLength)
        {
            return false;
        }

        normalized = text;
        return true;
    }
}
