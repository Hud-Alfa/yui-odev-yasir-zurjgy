namespace PaySync.Domain.Payments;

/// <summary>A transfer or withdrawal that its owner can confirm once, until it expires.</summary>
public sealed class PaymentAuthorization
{
    public required Guid Id { get; init; }

    public required Guid UserId { get; init; }

    public required TransactionType Type { get; init; }

    public required Guid SourceAccountId { get; init; }

    /// <summary>Only on transfers, like <see cref="RecipientMaskedName"/>.</summary>
    public Guid? DestinationAccountId { get; init; }

    public string? RecipientMaskedName { get; init; }

    public required decimal Amount { get; init; }

    public required string Currency { get; init; }

    public string? Description { get; init; }

    public required byte[] DetailsHash { get; init; }

    public short HashVersion { get; init; } = PaymentHash.Version;

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? ConsumedAt { get; private set; }

    public void Consume(DateTimeOffset now)
    {
        if (ConsumedAt is not null || now >= ExpiresAt)
        {
            throw new InvalidOperationException("The authorization is already used or has expired.");
        }

        ConsumedAt = now;
    }
}
