using PaySync.Application.Auditing;
using PaySync.Domain.Customers;

namespace PaySync.Application.Customers;

public interface ICustomerService
{
    Task<CustomerPage> ListAsync(CustomerFilter filter, int page, int pageSize, CancellationToken ct);

    Task<CustomerProfile?> FindAsync(Guid id, Guid? scope, CancellationToken ct);

    Task<CustomerResult> UpdateAsync(
        Guid id, Guid? scope, CustomerUpdate update, Guid userId, RequestOrigin origin, CancellationToken ct);

    // Admin için. Müşterinin durumu oldStatus değilse hiçbir şey değiştirmez; onay ayrıca
    // doğrulanmış e-posta ister.
    Task<CustomerResult> ChangeStatusAsync(
        Guid id,
        CustomerStatus oldStatus,
        CustomerStatus newStatus,
        string? reason,
        Guid adminId,
        RequestOrigin origin,
        CancellationToken ct);

    // Önce tutarı kontrol eder, geçersiz tutar PIN denemesine mal olmaz. Token almaz: istemci
    // bağlantıyı keserek yanlış PIN'in sayılmasını engelleyemez.
    Task<TransactionLimitResult> SetTransactionLimitAsync(
        Guid customerId, Guid userId, decimal amount, string pin, RequestOrigin origin);
}

public sealed record CustomerFilter(
    string? CustomerNumber, string? Email, string? Name, CustomerStatus? Status, bool OldestFirst);

public sealed record CustomerUpdate(string FirstName, string LastName, string? Phone, uint Version);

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

public sealed record CustomerResult(CustomerProfile? Customer, string? Error);

public sealed record TransactionLimitResult(TransactionLimits? Limits, string? Error, int? RemainingAttempts = null);
