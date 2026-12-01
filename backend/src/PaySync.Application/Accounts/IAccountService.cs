using PaySync.Application.Auditing;
using PaySync.Domain.Accounts;

namespace PaySync.Application.Accounts;

// Kapsam, çağıranın hesaplarını kullanabileceği tek müşteridir; admin için null.
// Başka hesap yokmuş gibi görünür, sistem hesabı da herkes için.
public interface IAccountService
{
    Task<AccountResult> OpenAsync(
        Guid customerId, Guid? scope, string currency, Guid actorUserId, RequestOrigin origin, CancellationToken ct);

    Task<IReadOnlyList<Account>?> ListAsync(
        Guid customerId, Guid? scope, AccountStatus? status, CancellationToken ct);

    Task<Account?> FindAsync(Guid id, Guid? scope, CancellationToken ct);

    Task<AccountResult> ChangeStatusAsync(
        Guid id, AccountStatus status, string reason, Guid adminId, RequestOrigin origin, CancellationToken ct);
}

public sealed record AccountResult(Account? Account, string? Error);
