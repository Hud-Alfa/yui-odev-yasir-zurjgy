using System.ComponentModel.DataAnnotations;

namespace PaySync.Infrastructure.Payments;

internal sealed class PaymentOptions : IValidatableObject
{
    [Range(1, 60)]
    public int AuthorizationMinutes { get; set; } = 5;

    // PostgreSQL'de 0 sınırsız bekleme demektir.
    [Range(1, 60_000)]
    public int LockTimeoutMilliseconds { get; set; } = 3_000;

    // Npgsql'de 0 sınırsız bekleme demektir.
    [Range(1, 60)]
    public int CommandTimeoutSeconds { get; set; } = 10;

    /// <summary>İlk denemeden sonraki tekrarlar.</summary>
    [Range(0, 5)]
    public int DeadlockRetries { get; set; } = 2;

    /// <summary>İlk tekrardan önce bunun 1-3 katı beklenir, süre her tekrarda ikiye katlanır.</summary>
    [Range(1, 1_000)]
    public int RetryDelayMilliseconds { get; set; } = 50;

    /// <summary>TX2'nin tekrarlar ve beklemeler dahil toplam süresi.</summary>
    [Range(1, 300)]
    public int ProcessingTimeoutSeconds { get; set; } = 20;

    [Range(1, 86_400)]
    public int RecoveryAfterSeconds { get; set; } = 120;

    [Range(1, 3_600)]
    public int RecoveryIntervalSeconds { get; set; } = 30;

    [Range(1, 1_000)]
    public int RecoveryBatchSize { get; set; } = 50;

    public TimeSpan CommandTimeout => TimeSpan.FromSeconds(CommandTimeoutSeconds);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // Yoksa recovery hâlâ çalışabilecek bir ödemeyi başarısız yapar.
        if (RecoveryAfterSeconds <= ProcessingTimeoutSeconds)
        {
            yield return new ValidationResult(
                "Payments:RecoveryAfterSeconds must be longer than Payments:ProcessingTimeoutSeconds.",
                [nameof(RecoveryAfterSeconds)]);
        }
    }
}
