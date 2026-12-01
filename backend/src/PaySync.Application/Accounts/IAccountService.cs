using PaySync.Application.Auditing;
using PaySync.Domain.Accounts;

namespace PaySync.Application.Accounts;

/// <summary>
/// A scope is the only customer whose accounts the caller may use, or null for an admin. Any
/// other account looks as if it did not exist, and so does a system account for everyone.
/// </summary>
public interface IAccountService
{
    /// <summary>The same rules apply when an admin opens the account.</summary>
    Task<AccountResult> OpenAsync(
        Guid customerId, Guid? scope, string currency, Guid actorUserId, RequestOrigin origin, CancellationToken ct);

    /// <summary>Includes closed accounts. Returns null if there is no such customer.</summary>
    Task<IReadOnlyList<Account>?> ListAsync(
        Guid customerId, Guid? scope, AccountStatus? status, CancellationToken ct);

    Task<Account?> FindAsync(Guid id, Guid? scope, CancellationToken ct);

    /// <summary>For admins. Only switches between active and passive.</summary>
    Task<AccountResult> ChangeStatusAsync(
        Guid id, AccountStatus status, string reason, Guid adminId, RequestOrigin origin, CancellationToken ct);
}

/// <summary>Either the account after the change or the code of the error.</summary>
public sealed record AccountResult(Account? Account, string? Error);
