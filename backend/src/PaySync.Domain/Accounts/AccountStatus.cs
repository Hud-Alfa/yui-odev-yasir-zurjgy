namespace PaySync.Domain.Accounts;

// Stored by name; the names must match the check constraint on accounts.status.
public enum AccountStatus
{
    Active,
    Passive,
    Closed,
}
