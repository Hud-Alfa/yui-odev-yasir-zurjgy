namespace PaySync.Domain.Payments;

// Stored by name; the names must match the check constraint on ledger_entries.direction.
public enum LedgerDirection
{
    Debit,
    Credit,
}
