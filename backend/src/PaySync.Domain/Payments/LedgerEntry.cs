namespace PaySync.Domain.Payments;

public sealed class LedgerEntry
{
    public required Guid Id { get; init; }

    public required Guid TransactionId { get; init; }

    public required Guid AccountId { get; init; }

    public required LedgerDirection Direction { get; init; }

    public required decimal Amount { get; init; }

    public decimal? BalanceAfter { get; init; }

    public long? AccountVersion { get; init; }

    /// <summary>Bir hesapta asla geriye gitmez.</summary>
    public required DateTimeOffset PostedAt { get; init; }
}
