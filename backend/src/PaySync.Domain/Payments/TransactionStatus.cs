namespace PaySync.Domain.Payments;

// Stored by name; the names must match the check constraint on transactions.status.
public enum TransactionStatus
{
    Pending,
    Succeeded,
    Failed,
}
