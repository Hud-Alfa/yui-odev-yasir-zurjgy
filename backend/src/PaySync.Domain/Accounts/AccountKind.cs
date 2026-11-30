namespace PaySync.Domain.Accounts;

// Stored by name; the names must match the check constraint on accounts.kind.
public enum AccountKind
{
    Customer,
    System,
}
