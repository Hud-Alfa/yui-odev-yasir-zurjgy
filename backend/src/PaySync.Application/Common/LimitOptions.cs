using System.ComponentModel.DataAnnotations;
using PaySync.Domain.Common;

namespace PaySync.Application.Common;

public sealed class LimitOptions : IValidatableObject
{
    /// <summary>In TRY, for one transaction.</summary>
    public decimal SystemMaxTransactionLimit { get; set; } = 50_000;

    /// <summary>For one customer. Closed accounts do not count.</summary>
    [Range(1, 100)]
    public int MaxOpenAccounts { get; set; } = 5;

    /// <summary>The wrong attempt with this number locks the PIN.</summary>
    [Range(1, 10)]
    public int MaxPinAttempts { get; set; } = 5;

    /// <summary>The last page of a list, because the database also reads the rows of every page before it.</summary>
    [Range(1, 10_000)]
    public int MaxPage { get; set; } = 500;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // The scale also rejects "50.000", which means 50 here and not 50 thousand.
        if (SystemMaxTransactionLimit is <= 0 or > Money.MaxAbsoluteValue || SystemMaxTransactionLimit.Scale > 2)
        {
            yield return new ValidationResult(
                "Limits:SystemMaxTransactionLimit must be a positive amount with at most 2 decimals.",
                [nameof(SystemMaxTransactionLimit)]);
        }
    }
}
