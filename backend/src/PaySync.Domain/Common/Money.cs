namespace PaySync.Domain.Common;

// En çok 2 ondalıklı TRY tutarı, numeric(19,2) sınırında. Fazla ondalık yuvarlanmaz, reddedilir.
public readonly record struct Money
{
    // 17 tam hane + 2 ondalık = numeric(19,2).
    public const decimal MaxAbsoluteValue = 99_999_999_999_999_999.99m;

    private Money(decimal amount) => Amount = amount;

    public decimal Amount { get; }

    // Sayısal karşılaştırma: 10.500m geçer, 10.005m geçmez.
    public static bool IsValid(decimal amount) =>
        decimal.Round(amount, 2) == amount && Math.Abs(amount) <= MaxAbsoluteValue;

    public static Money From(decimal amount) =>
        IsValid(amount)
            ? new Money(amount)
            : throw new ArgumentOutOfRangeException(
                nameof(amount), amount, "Amount has more than 2 decimal places or exceeds numeric(19,2).");
}
