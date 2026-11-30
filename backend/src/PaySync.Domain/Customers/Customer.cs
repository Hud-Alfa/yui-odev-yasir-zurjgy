namespace PaySync.Domain.Customers;

public sealed class Customer
{
    public required Guid Id { get; init; }

    public required string CustomerNumber { get; init; }

    public required string FirstName { get; set; }

    public required string LastName { get; set; }

    public string? Phone { get; set; }

    public required CustomerStatus Status { get; set; }

    /// <summary>Personal limit per transaction; null means there is no personal limit.</summary>
    public decimal? TransactionLimit { get; set; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset UpdatedAt { get; set; }
}
