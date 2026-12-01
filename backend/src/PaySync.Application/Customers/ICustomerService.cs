using PaySync.Application.Auditing;
using PaySync.Domain.Customers;

namespace PaySync.Application.Customers;

/// <summary>
/// A scope is the only customer whose records the caller may use, or null for an admin. Any
/// other customer looks as if it did not exist.
/// </summary>
public interface ICustomerService
{
    Task<CustomerPage> ListAsync(CustomerFilter filter, int page, int pageSize, CancellationToken ct);

    Task<CustomerProfile?> FindAsync(Guid id, Guid? scope, CancellationToken ct);

    /// <summary>Changes nothing if the version is not the current one.</summary>
    Task<CustomerResult> UpdateAsync(
        Guid id, Guid? scope, CustomerUpdate update, Guid userId, RequestOrigin origin, CancellationToken ct);

    /// <summary>
    /// For admins. Changes nothing unless the customer has the status <paramref name="oldStatus"/>.
    /// Approval also needs a verified email.
    /// </summary>
    Task<CustomerResult> ChangeStatusAsync(
        Guid id,
        CustomerStatus oldStatus,
        CustomerStatus newStatus,
        string? reason,
        Guid adminId,
        RequestOrigin origin,
        CancellationToken ct);

    /// <summary>
    /// Checks the amount first, so an invalid one does not cost a PIN attempt. It takes no
    /// token, so a client cannot keep a wrong PIN from being counted by disconnecting.
    /// </summary>
    Task<TransactionLimitResult> SetTransactionLimitAsync(
        Guid customerId, Guid userId, decimal amount, string pin, RequestOrigin origin);
}

/// <param name="CustomerNumber">Exact, like the email.</param>
/// <param name="Name">Any part of the full name.</param>
public sealed record CustomerFilter(
    string? CustomerNumber, string? Email, string? Name, CustomerStatus? Status, bool OldestFirst);

public sealed record CustomerUpdate(string FirstName, string LastName, string? Phone, uint Version);

/// <param name="Version">Changes with every update of the customer.</param>
public sealed record CustomerProfile(
    Guid Id,
    string CustomerNumber,
    string Email,
    string FirstName,
    string LastName,
    string? Phone,
    CustomerStatus Status,
    DateTimeOffset CreatedAt,
    uint Version);

public sealed record CustomerPage(IReadOnlyList<CustomerProfile> Items, int Page, int PageSize, bool HasNext);

/// <summary>Either the customer after the change or the code of the error.</summary>
public sealed record CustomerResult(CustomerProfile? Customer, string? Error);

/// <summary>Either the new limits or the code of the error.</summary>
/// <param name="RemainingAttempts">Set when the PIN was wrong but is not locked yet.</param>
public sealed record TransactionLimitResult(TransactionLimits? Limits, string? Error, int? RemainingAttempts = null);
