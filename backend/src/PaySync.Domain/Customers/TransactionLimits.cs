namespace PaySync.Domain.Customers;

/// <param name="Personal">Null if the customer has not set one.</param>
public sealed record TransactionLimits(decimal? Personal, decimal SystemMax)
{
    /// <summary>The limit for one transfer or withdrawal. Deposits only have the system limit.</summary>
    public decimal Effective => Math.Min(Personal ?? SystemMax, SystemMax);
}
