namespace PaySync.Domain.Accounts;

// Adıyla saklanır; adlar accounts.status CHECK kısıtıyla eşleşmeli.
public enum AccountStatus
{
    Active,
    Passive,
    Closed,
}
