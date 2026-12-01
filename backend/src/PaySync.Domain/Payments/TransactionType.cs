namespace PaySync.Domain.Payments;

// Adıyla saklanır ve ödeme hash'inin parçasıdır. Adlar transactions.type ve
// payment_authorizations.type CHECK kısıtlarıyla eşleşmeli.
public enum TransactionType
{
    Deposit,
    Withdrawal,
    Transfer,
}
