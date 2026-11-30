namespace PaySync.Domain.Accounts;

public sealed class Account
{
    public required Guid Id { get; init; }

    public required string AccountNumber { get; init; }

    public required AccountKind Kind { get; init; }

    /// <summary>Null on system accounts, like <see cref="Balance"/> and <see cref="Version"/>.</summary>
    public Guid? CustomerId { get; init; }

    public required string Currency { get; init; }

    public decimal? Balance { get; set; }

    public required AccountStatus Status { get; set; }

    public long? Version { get; set; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }
}
