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

    // Numeric comparison: 10.500m passes, 10.005m does not.
    public static bool IsValid(decimal amount) =>
        decimal.Round(amount, 2) == amount && Math.Abs(amount) <= MaxAbsoluteValue;

    public static Money From(decimal amount) =>
        IsValid(amount)
            ? new Money(amount)
            : throw new ArgumentOutOfRangeException(
                nameof(amount), amount, "Amount has more than 2 decimal places or exceeds numeric(19,2).");
}
