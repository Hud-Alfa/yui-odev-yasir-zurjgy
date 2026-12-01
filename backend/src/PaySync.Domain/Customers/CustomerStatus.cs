namespace PaySync.Domain.Customers;

// Adıyla saklanır; adlar customers.status CHECK kısıtıyla eşleşmeli.
public enum CustomerStatus
{
    PendingApproval,
    Active,
    Rejected,
    Suspended,
}
