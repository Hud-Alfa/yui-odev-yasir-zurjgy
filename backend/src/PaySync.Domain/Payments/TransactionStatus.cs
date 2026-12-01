namespace PaySync.Domain.Payments;

// Adıyla saklanır; adlar transactions.status CHECK kısıtıyla eşleşmeli.
public enum TransactionStatus
{
    Pending,
    Succeeded,
    Failed,
}
