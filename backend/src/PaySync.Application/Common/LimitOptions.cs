using System.ComponentModel.DataAnnotations;
using PaySync.Domain.Common;

namespace PaySync.Application.Common;

public sealed class LimitOptions : IValidatableObject
{
    public decimal SystemMaxTransactionLimit { get; set; } = 50_000;

    // Kapalı hesaplar sayılmaz.
    [Range(1, 100)]
    public int MaxOpenAccounts { get; set; } = 5;

    [Range(1, 10)]
    public int MaxPinAttempts { get; set; } = 5;

    /// <summary>İzin verilen son sayfa; veritabanı önceki sayfaların satırlarını da okur.</summary>
    [Range(1, 10_000)]
    public int MaxPage { get; set; } = 500;

    /// <summary>Raporda to - from farkı en çok bu kadar gün olabilir.</summary>
    [Range(1, 3_660)]
    public int MaxReportDays { get; set; } = 366;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // Ölçek kontrolü "50.000" değerini de reddeder; burada 50 demektir, 50 bin değil.
        if (SystemMaxTransactionLimit is <= 0 or > Money.MaxAbsoluteValue || SystemMaxTransactionLimit.Scale > 2)
        {
            yield return new ValidationResult(
                "Limits:SystemMaxTransactionLimit must be a positive amount with at most 2 decimals.",
                [nameof(SystemMaxTransactionLimit)]);
        }
    }
}
