namespace PaySync.Domain.Payments;

public sealed class Transaction
{
    public required Guid Id { get; init; }

    public required string ReferenceNumber { get; init; }

    public required TransactionType Type { get; init; }

    public TransactionStatus Status { get; private set; } = TransactionStatus.Pending;

    public required Guid InitiatedByUserId { get; init; }

    /// <summary>Only on transfers and withdrawals; deposits have an <see cref="IdempotencyKey"/>.</summary>
    public Guid? AuthorizationId { get; init; }

    public string? IdempotencyKey { get; init; }

    public required byte[] RequestHash { get; init; }

    public short HashVersion { get; init; } = PaymentHash.Version;

    /// <summary>Null on deposits.</summary>
    public Guid? SourceAccountId { get; init; }

    /// <summary>Null on withdrawals.</summary>
    public Guid? DestinationAccountId { get; init; }

    public required decimal Amount { get; init; }

    public required string Currency { get; init; }

    public string? Description { get; init; }

    /// <summary>Only on failed transactions.</summary>
    public string? ErrorCode { get; private set; }

    public required DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public void Succeed(DateTimeOffset now) => Complete(TransactionStatus.Succeeded, null, now);

    public void Fail(string errorCode, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        Complete(TransactionStatus.Failed, errorCode, now);
    }

    private void Complete(TransactionStatus status, string? errorCode, DateTimeOffset now)
    {
        if (Status != TransactionStatus.Pending)
        {
            throw new InvalidOperationException($"The transaction is already {Status}.");
        }

        Status = status;
        ErrorCode = errorCode;
        CompletedAt = now;
    }
}
