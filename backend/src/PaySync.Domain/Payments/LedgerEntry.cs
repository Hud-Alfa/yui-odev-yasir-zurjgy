namespace PaySync.Domain.Payments;

public sealed class LedgerEntry
{
    public required Guid Id { get; init; }

    public required Guid TransactionId { get; init; }

    public required Guid AccountId { get; init; }

    public required LedgerDirection Direction { get; init; }

    public required decimal Amount { get; init; }

    /// <summary>Null on system accounts, like <see cref="AccountVersion"/>.</summary>
    public decimal? BalanceAfter { get; init; }

    public long? AccountVersion { get; init; }

    /// <summary>Never goes back within an account.</summary>
    public required DateTimeOffset PostedAt { get; init; }
}
