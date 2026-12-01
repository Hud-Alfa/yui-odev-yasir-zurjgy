namespace PaySync.Domain.Customers;

public sealed record TransactionLimits(decimal? Personal, decimal SystemMax)
{
    /// <summary>Tek transfer veya çekim limiti; para yatırmada yalnızca sistem limiti var.</summary>
    public decimal Effective => Math.Min(Personal ?? SystemMax, SystemMax);
}
