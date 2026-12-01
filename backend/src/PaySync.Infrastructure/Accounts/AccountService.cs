using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PaySync.Application.Accounts;
using PaySync.Application.Auditing;
using PaySync.Application.Common;
using PaySync.Domain.Accounts;
using PaySync.Domain.Common;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Customers;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Accounts;

internal sealed class AccountService(
    PaySyncDbContext db, IOptions<LimitOptions> limits, TimeProvider time) : IAccountService
{
    public async Task<AccountResult> OpenAsync(
        Guid customerId, Guid? scope, string currency, Guid actorUserId, RequestOrigin origin, CancellationToken ct)
    {
        if (scope is not null && scope != customerId)
        {
            return new AccountResult(null, ErrorCodes.NotFound);
        }

        // The lock makes parallel requests for one customer count one after the other.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.LockCustomerAsync(customerId, ct) is not { } customer)
        {
            return new AccountResult(null, ErrorCodes.NotFound);
        }

        if (customer.Status != CustomerStatus.Active)
        {
            return new AccountResult(null, ErrorCodes.CustomerNotActive);
        }

        var open = await db.Accounts.CountAsync(
            a => a.CustomerId == customerId && a.Status != AccountStatus.Closed, ct);
        if (open >= limits.Value.MaxOpenAccounts)
        {
            return new AccountResult(null, ErrorCodes.AccountLimitReached);
        }

        var now = time.GetDatabaseNow();
        var account = new Account
        {
            Id = Guid.CreateVersion7(),
            AccountNumber = await CreateAccountNumberAsync(ct),
            Kind = AccountKind.Customer,
            CustomerId = customerId,
            Currency = currency,
            Balance = 0,
            Status = AccountStatus.Active,
            Version = 0,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Accounts.Add(account);
        db.AuditLogs.Add(AuditLog.Create(
            AuditActions.AccountOpened, now, origin, actorUserId, (nameof(Account), account.Id)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new AccountResult(account, null);
    }

    public async Task<IReadOnlyList<Account>?> ListAsync(
        Guid customerId, Guid? scope, AccountStatus? status, CancellationToken ct)
    {
        if ((scope is not null && scope != customerId) || !await db.Customers.AnyAsync(c => c.Id == customerId, ct))
        {
            return null;
        }

        // System accounts belong to no customer, so they are never found.
        return await db.Accounts.AsNoTracking()
            .Where(a => a.CustomerId == customerId && (status == null || a.Status == status))
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .ToListAsync(ct);
    }

    public Task<Account?> FindAsync(Guid id, Guid? scope, CancellationToken ct) =>
        db.Accounts.AsNoTracking().SingleOrDefaultAsync(
            a => a.Id == id && a.Kind == AccountKind.Customer && (scope == null || a.CustomerId == scope), ct);

    public async Task<AccountResult> ChangeStatusAsync(
        Guid id, AccountStatus status, string reason, Guid adminId, RequestOrigin origin, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var account = (await db.Accounts
            .FromSql($"SELECT * FROM accounts WHERE id = {id} AND kind = 'Customer' FOR NO KEY UPDATE")
            .ToListAsync(ct)).SingleOrDefault();
        if (account is null)
        {
            return new AccountResult(null, ErrorCodes.NotFound);
        }

        var from = account.Status;
        if ((from, status) is not ((AccountStatus.Active, AccountStatus.Passive)
            or (AccountStatus.Passive, AccountStatus.Active)))
        {
            return new AccountResult(null, ErrorCodes.InvalidStateTransition);
        }

        var now = time.GetDatabaseNow();
        account.Status = status;
        account.UpdatedAt = now;
        db.AuditLogs.Add(AuditLog.Create(
            AuditActions.AccountStatusChanged, now, origin, adminId, (nameof(Account), id),
            new { from = from.ToString(), to = status.ToString(), reason }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new AccountResult(account, null);
    }

    // The first digit is never 0: only system accounts start with it.
    // shortcut: like customer numbers, two requests that draw the same one of 900 billion
    // numbers before either commits end in a 500 for one of them. Retry the insert when
    // thousands run at once.
    private async Task<string> CreateAccountNumberAsync(CancellationToken ct)
    {
        string number;
        do
        {
            number = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString(CultureInfo.InvariantCulture)
                + RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        }
        while (await db.Accounts.AnyAsync(a => a.AccountNumber == number, ct));

        return number;
    }
}
