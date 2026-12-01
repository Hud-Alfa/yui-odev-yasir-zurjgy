using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PaySync.Application.Auditing;
using PaySync.Application.Common;
using PaySync.Domain.Accounts;
using PaySync.Domain.Common;
using PaySync.Domain.Customers;
using PaySync.Domain.Payments;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Payments;

// TX2: para yalnızca burada taşınır.
internal sealed partial class PaymentProcessor(
    TransactionRunner runner,
    IOptions<PaymentOptions> options,
    IOptions<LimitOptions> limits,
    TimeProvider time,
    ILogger<PaymentProcessor> logger)
{
    // Pending işlemi sonuçlandırır, sonuçlanmış olana dokunmaz. Hata fırlatırsa işlem yine de
    // sonuçlanmış olabilir; çağıran kalıcı durumu okumalı.
    public Task<Transaction> ProcessAsync(Guid id, RequestOrigin origin)
    {
        var limit = TimeSpan.FromSeconds(options.Value.ProcessingTimeoutSeconds);
        // Süre WaitAsync'e token ile verilmez: takılan sunucuda Npgsql'in iptali token'ın diğer geri çağrılarını
        // da bekletir. Bırakılan deneme kendi token'ıyla biter; satır kilidi ve durum kontrolü paranın ikinci
        // kez taşınmasını önler.
        return RunAsync().WaitAsync(limit, time);

        async Task<Transaction> RunAsync()
        {
            using var timeout = new CancellationTokenSource(limit, time);
            try
            {
                return await runner.RunAsync(attempt => ProcessAsync(attempt, id, origin), timeout.Token);
            }
            // Örneğin defter trigger'ı: iş kuralı değil, birinin bakması gerekir. Çağıran beklemeyi bırakmış
            // olabilir, bu yüzden burada loglanır.
            catch (Exception e) when (!e.IsTemporary())
            {
                var error = e.FindServerError();
                LogUnexpected(logger, id, e.DescribeTypes(), error?.SqlState, error?.ConstraintName, e.StackTrace);
                throw;
            }
        }
    }

    // Kilit sırası: işlem, müşteri, hesaplar.
    private async Task<Transaction> ProcessAsync(TransactionAttempt attempt, Guid id, RequestOrigin origin)
    {
        var (db, ct) = (attempt.Db, attempt.Token);
        var transaction = (await db.Transactions
            .FromSql($"SELECT * FROM transactions WHERE id = {id} FOR NO KEY UPDATE")
            .ToListAsync(ct)).Single();
        if (transaction.Status != TransactionStatus.Pending)
        {
            return transaction;
        }

        // Kontrol edilen alanlar değişmez, bu yüzden hesap kilitlerinden önce bakılabilir.
        var error = await IsIntactAsync(db, transaction, ct) ? null : ErrorCodes.IntegrityCheckFailed;
        if (error is null)
        {
            // Paylaşımlı kilit; bu transaction bitene kadar müşteri askıya alınamaz, limiti değişemez.
            var customer = (await db.Customers
                .FromSql(
                    $"""
                    SELECT c.*, c.xmin FROM customers c JOIN users u ON u.customer_id = c.id
                    WHERE u.id = {transaction.InitiatedByUserId} FOR SHARE OF c
                    """)
                .AsNoTracking()
                .ToListAsync(ct)).SingleOrDefault();
            // Sistem hesabı kilitlenmez, bakiyesi yok.
            var ids = new[] { transaction.SourceAccountId, transaction.DestinationAccountId }.OfType<Guid>().ToArray();
            var accounts = await db.Accounts
                .FromSql(
                    $"""
                    SELECT * FROM accounts WHERE id = ANY ({ids}) AND kind = 'Customer'
                    ORDER BY id FOR NO KEY UPDATE
                    """)
                .ToListAsync(ct);
            var source = accounts.SingleOrDefault(a => a.Id == transaction.SourceAccountId);
            var destination = accounts.SingleOrDefault(a => a.Id == transaction.DestinationAccountId);
            error = accounts.Count == ids.Length
                ? FindError(transaction, customer, source, destination)
                : ErrorCodes.IntegrityCheckFailed;
            if (error is null)
            {
                await PostAsync(db, transaction, source, destination, ct);
            }
        }

        if (error is not null)
        {
            var now = time.GetDatabaseNow();
            transaction.Fail(error, now);
            if (error == ErrorCodes.IntegrityCheckFailed)
            {
                db.AuditLogs.Add(AuditLog.Create(
                    AuditActions.IntegrityCheckFailed, now, origin, transaction.InitiatedByUserId,
                    (nameof(Transaction), transaction.Id)));
            }
        }

        await db.SaveChangesAsync(ct);
        await attempt.CommitAsync();
        return transaction;
    }

    private static async Task<bool> IsIntactAsync(
        PaySyncDbContext db, Transaction transaction, CancellationToken ct)
    {
        var hash = PaymentHash.Compute(
            transaction.Type,
            transaction.InitiatedByUserId,
            transaction.SourceAccountId,
            transaction.DestinationAccountId,
            transaction.Amount,
            transaction.Currency,
            transaction.Description);
        if (!hash.AsSpan().SequenceEqual(transaction.RequestHash))
        {
            return false;
        }

        if (transaction.Type == TransactionType.Deposit)
        {
            return true;
        }

        var authorization = await db.PaymentAuthorizations.AsNoTracking()
            .SingleAsync(a => a.Id == transaction.AuthorizationId, ct);
        return authorization.ConsumedAt is not null
            && authorization.UserId == transaction.InitiatedByUserId
            && authorization.DetailsHash.AsSpan().SequenceEqual(transaction.RequestHash);
    }

    // Yalnızca kilitli satırlarla çağırın.
    private string? FindError(Transaction transaction, Customer? customer, Account? source, Account? destination)
    {
        // Yüklemede hedef, diğerlerinde kaynak başlatanındır. Transferin alıcısında müşteriye bakılmaz.
        var own = source ?? destination;
        Account[] accounts = [.. new[] { source, destination }.OfType<Account>()];
        if (customer is null
            || own?.CustomerId != customer.Id
            || accounts.Any(a => a.Currency != transaction.Currency))
        {
            return ErrorCodes.IntegrityCheckFailed;
        }

        if (customer.Status != CustomerStatus.Active)
        {
            return ErrorCodes.CustomerNotActive;
        }

        foreach (var account in accounts)
        {
            if (account.FindStatusError() is { } error)
            {
                return error;
            }
        }

        var limit = new TransactionLimits(customer.TransactionLimit, limits.Value.SystemMaxTransactionLimit);
        if (transaction.Amount > (transaction.Type == TransactionType.Deposit ? limit.SystemMax : limit.Effective))
        {
            return ErrorCodes.TransactionLimitExceeded;
        }

        if (source?.Balance < transaction.Amount)
        {
            return ErrorCodes.InsufficientFunds;
        }

        return destination?.Balance > Money.MaxAbsoluteValue - transaction.Amount
            ? ErrorCodes.BalanceLimitExceeded
            : null;
    }

    private async Task PostAsync(
        PaySyncDbContext db, Transaction transaction, Account? source, Account? destination, CancellationToken ct)
    {
        // Saat geri kalsa da hesap içinde zaman geriye gitmez.
        var now = time.GetDatabaseNow();
        var postedAt = now;
        foreach (var account in new[] { source, destination }.OfType<Account>().Where(a => a.Version > 0))
        {
            var previous = await db.LedgerEntries
                .Where(e => e.AccountId == account.Id && e.AccountVersion == account.Version)
                .Select(e => (DateTimeOffset?)e.PostedAt)
                .SingleOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("An account has a version without a ledger entry.");
            postedAt = previous > postedAt ? previous : postedAt;
        }

        var systemAccountId = await db.Accounts
            .Where(a => a.Kind == AccountKind.System && a.Currency == transaction.Currency)
            .Select(a => a.Id)
            .SingleAsync(ct);
        AddEntry(LedgerDirection.Debit, source, -transaction.Amount);
        AddEntry(LedgerDirection.Credit, destination, transaction.Amount);
        transaction.Succeed(postedAt);

        void AddEntry(LedgerDirection direction, Account? account, decimal change)
        {
            if (account is not null)
            {
                account.Balance += change;
                account.Version++;
                account.UpdatedAt = now;
            }

            db.LedgerEntries.Add(new LedgerEntry
            {
                Id = Guid.CreateVersion7(),
                TransactionId = transaction.Id,
                AccountId = account?.Id ?? systemAccountId,
                Direction = direction,
                Amount = transaction.Amount,
                BalanceAfter = account?.Balance,
                AccountVersion = account?.Version,
                PostedAt = postedAt,
            });
        }
    }

    [LoggerMessage(
        LogLevel.Critical,
        "Payment {TransactionId} could not be processed and needs attention ({ExceptionTypes}, "
        + "SQLSTATE {SqlState}, constraint {Constraint}) at {StackTrace}")]
    private static partial void LogUnexpected(
        ILogger logger,
        Guid transactionId,
        string exceptionTypes,
        string? sqlState,
        string? constraint,
        string? stackTrace);
}

internal static class AccountPaymentStatus
{
    public static string? FindStatusError(this Account account) => account.Status switch
    {
        AccountStatus.Active => null,
        AccountStatus.Passive => ErrorCodes.AccountPassive,
        _ => ErrorCodes.AccountClosed,
    };
}
