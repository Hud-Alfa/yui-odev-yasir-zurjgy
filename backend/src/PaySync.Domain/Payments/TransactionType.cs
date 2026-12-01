namespace PaySync.Domain.Payments;

// Stored by name and part of the payment hash. The names must match the check constraints on
// transactions.type and payment_authorizations.type.
public enum TransactionType
{
    Deposit,
    Withdrawal,
    Transfer,
}
