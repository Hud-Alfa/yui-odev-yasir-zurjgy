namespace PaySync.Domain.Customers;

// Stored by name; the names must match the check constraint on customers.status.
public enum CustomerStatus
{
    PendingApproval,
    Active,
    Rejected,
    Suspended,
}
