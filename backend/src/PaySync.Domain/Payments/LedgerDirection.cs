namespace PaySync.Domain.Payments;

// Adıyla saklanır; adlar ledger_entries.direction CHECK kısıtıyla eşleşmeli.
public enum LedgerDirection
{
    Debit,
    Credit,
}
