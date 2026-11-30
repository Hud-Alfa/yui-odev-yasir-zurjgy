namespace PaySync.Domain.Common;

/// <summary>
/// TRY amount with at most 2 decimals, within numeric(19,2). Extra decimals are rejected, not rounded.
/// </summary>
public readonly record struct Money
{
    // 17 integer digits + 2 decimals = numeric(19,2).
    public const decimal MaxAbsoluteValue = 99_999_999_999_999_999.99m;

    private Money(decimal amount) => Amount = amount;

    /// <remarks><c>default(Money)</c> is a valid zero amount.</remarks>
    public decimal Amount { get; }

    public static Money From(decimal amount)
    {
        // Numeric comparison: 10.500m passes, 10.005m does not.
        if (decimal.Round(amount, 2) != amount)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "Amount has more than 2 decimal places.");
        }

        if (Math.Abs(amount) > MaxAbsoluteValue)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "Amount exceeds numeric(19,2).");
        }

        return new Money(amount);
    }
}
