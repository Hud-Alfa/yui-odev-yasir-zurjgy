using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using PaySync.Application.Auditing;
using PaySync.Application.Common;
using PaySync.Application.Payments;
using PaySync.Domain.Accounts;
using PaySync.Domain.Common;
using PaySync.Domain.Customers;
using PaySync.Domain.Payments;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Identity;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Payments;

// Hazırlama ve TX1. db yalnızca hazırlama ve ön kontroller içindir; TX1 her denemede kendi context'ini kullanır.
internal sealed partial class PaymentService(
    PaySyncDbContext db,
    IServiceScopeFactory scopes,
    TransactionRunner runner,
    PaymentProcessor processor,
    IOptions<PaymentOptions> options,
    IOptions<LimitOptions> limits,
    TimeProvider time,
    ILogger<PaymentService> logger) : IPaymentService
{
    private const string InsertTransaction =
        """
        INSERT INTO transactions (id, reference_number, type, status, initiated_by_user_id, authorization_id,
            idempotency_key, request_hash, hash_version, source_account_id, destination_account_id, amount, currency,
            description, created_at)
        VALUES ({0}, {1}, {2}, {3}, {4}, {5}, {6}, {7}, {8}, {9}, {10}, {11}, {12}, {13}, {14})
        """;

    public async Task<PrepareResult> PrepareAsync(
        PaymentCaller caller, PaymentInput input, string? recipientAccountNumber, CancellationToken ct)
    {
        db.Database.SetCommandTimeout(options.Value.CommandTimeout);
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == caller.CustomerId, ct);
        if (customer.Status != CustomerStatus.Active)
        {
            return new PrepareResult(null, ErrorCodes.CustomerNotActive);
        }

        var source = await FindAccountAsync(caller, input.AccountId, ct);
        if (source is null)
        {
            return new PrepareResult(null, ErrorCodes.NotFound);
        }

        var limit = new TransactionLimits(customer.TransactionLimit, limits.Value.SystemMaxTransactionLimit).Effective;
        if (!PaymentRules.IsValidAmount(input.Amount) || input.Amount > limit)
        {
            return Invalid(PaymentField.Amount);
        }

        if (!PaymentRules.TryNormalizeDescription(input.Description, out var description))
        {
            return Invalid(PaymentField.Description);
        }

        if (source.AccountNumber == recipientAccountNumber)
        {
            return Invalid(PaymentField.DestinationAccountNumber);
        }

        if (source.FindStatusError() is { } error)
        {
            return new PrepareResult(null, error);
        }

        var type = TransactionType.Withdrawal;
        Guid? recipientId = null;
        string? recipientName = null;
        if (recipientAccountNumber is not null)
        {
            // Alıcının müşteri durumuna bakılmaz, yoksa askıda olduğu açığa çıkardı.
            var recipient = await (
                from account in db.Accounts
                join owner in db.Customers on account.CustomerId equals owner.Id
                where account.AccountNumber == recipientAccountNumber
                    && account.Kind == AccountKind.Customer
                    && account.Status == AccountStatus.Active
                    && account.Currency == input.Currency
                select new { account.Id, owner.FirstName, owner.LastName }).SingleOrDefaultAsync(ct);
            if (recipient is null)
            {
                return new PrepareResult(null, ErrorCodes.RecipientUnavailable);
            }

            type = TransactionType.Transfer;
            recipientId = recipient.Id;
            recipientName = $"{Mask(recipient.FirstName)} {Mask(recipient.LastName)}";
        }

        var authorization = new PaymentAuthorization
        {
            Id = Guid.CreateVersion7(),
            UserId = caller.UserId,
            Type = type,
            SourceAccountId = source.Id,
            DestinationAccountId = recipientId,
            RecipientMaskedName = recipientName,
            Amount = input.Amount,
            Currency = input.Currency,
            Description = description,
            DetailsHash = PaymentHash.Compute(
                type, caller.UserId, source.Id, recipientId, input.Amount, input.Currency, description),
            // Her biri karşılaştırıldığı saatle: ilki PIN'in changed_at değeriyle, ikincisi onay anıyla.
            CreatedAt = await db.GetDatabaseClockAsync(ct),
            ExpiresAt = time.GetDatabaseNow().AddMinutes(options.Value.AuthorizationMinutes),
        };
        db.PaymentAuthorizations.Add(authorization);
        await db.SaveChangesAsync(ct);
        return new PrepareResult(
            new PreparedPayment(authorization, source.AccountNumber, recipientAccountNumber), null);

        static PrepareResult Invalid(PaymentField field) => new(null, ErrorCodes.ValidationFailed, field);
    }

    public Task<PaymentResult> ConfirmAsync(
        PaymentCaller caller, Guid authorizationId, string pin, byte[] detailsHash)
    {
        var transactionId = Guid.CreateVersion7();
        return ExecuteAsync(caller, transactionId, () => runner.RunAsync(
            attempt => ConfirmAsync(attempt, caller, authorizationId, pin, detailsHash, transactionId),
            CancellationToken.None));
    }

    public async Task<PaymentResult> DepositAsync(
        PaymentCaller caller, PaymentInput input, string idempotencyKey, CancellationToken ct)
    {
        db.Database.SetCommandTimeout(options.Value.CommandTimeout);
        if (await FindAccountAsync(caller, input.AccountId, ct) is null)
        {
            return new PaymentResult(null, ErrorCodes.NotFound);
        }

        // Sistem sınırı sonradan düştüyse de kullanılmış anahtar ilk sonucu döndürür.
        if (!PaymentRules.IsValidAmount(input.Amount)
            || (input.Amount > limits.Value.SystemMaxTransactionLimit
                && !await db.Transactions.AnyAsync(
                    t => t.InitiatedByUserId == caller.UserId && t.IdempotencyKey == idempotencyKey, ct)))
        {
            return Invalid(PaymentField.Amount);
        }

        if (!PaymentRules.TryNormalizeDescription(input.Description, out var description))
        {
            return Invalid(PaymentField.Description);
        }

        input = input with { Description = description };
        var transactionId = Guid.CreateVersion7();
        return await ExecuteAsync(
            caller, transactionId, () => StartDepositAsync(caller, input, idempotencyKey, transactionId));

        static PaymentResult Invalid(PaymentField field) =>
            new(null, ErrorCodes.ValidationFailed, InvalidField: field);
    }

    // TX1'i, gerekiyorsa TX2'yi çalıştırır ve cevabı kalıcı durumdan kurar.
    private async Task<PaymentResult> ExecuteAsync(
        PaymentCaller caller, Guid transactionId, Func<Task<Start>> start)
    {
        Start started;
        try
        {
            started = await start();
        }
        catch (Exception e) when (e.IsTemporary())
        {
            LogTemporary(logger, transactionId, e.DescribeTypes(), e.FindServerError()?.SqlState);
            // Satır yoksa COMMIT geri alınmış ya da hâlâ sürüyor olabilir; yeniden denenmez.
            var committed = e is CommitUnknownException ? await TryFindAsync(transactionId, caller) : null;
            started = new Start(committed?.Transaction, ErrorCodes.TemporarilyUnavailable);
        }

        if (started.Transaction is not { } transaction)
        {
            return new PaymentResult(null, started.Error, RemainingAttempts: started.RemainingAttempts);
        }

        var pendingError = ErrorCodes.TemporarilyUnavailable;
        if (transaction.Status == TransactionStatus.Pending)
        {
            // Başka bir çağrının işlemini yalnızca o çağrı veya recovery sonuçlandırır.
            if (transaction.Id != transactionId)
            {
                return new PaymentResult(null, ErrorCodes.TransactionInProgress, transaction.ReferenceNumber);
            }

            try
            {
                await processor.ProcessAsync(transactionId, caller.Origin);
            }
            catch (Exception e) when (e.IsTemporary())
            {
                LogTemporary(logger, transactionId, e.DescribeTypes(), e.FindServerError()?.SqlState);
            }
            catch (Exception)
            {
                // İşlem Pending kalır; alarmı PaymentProcessor loglar.
                pendingError = ErrorCodes.InternalError;
            }
        }

        var details = await TryFindAsync(transaction.Id, caller);
        return details?.Transaction.Status switch
        {
            TransactionStatus.Succeeded => new PaymentResult(details),
            TransactionStatus.Failed =>
                new PaymentResult(null, details.Transaction.ErrorCode, transaction.ReferenceNumber),
            _ => new PaymentResult(null, pendingError, transaction.ReferenceNumber),
        };
    }

    // Kilit sırası: yetkilendirme, PIN, yeni işlem. Adımların sırası hata kodlarını belirler.
    private async Task<Start> ConfirmAsync(
        TransactionAttempt attempt,
        PaymentCaller caller,
        Guid authorizationId,
        string pin,
        byte[] detailsHash,
        Guid transactionId)
    {
        var authorization = (await attempt.Db.PaymentAuthorizations
            .FromSql(
                $"""
                SELECT * FROM payment_authorizations WHERE id = {authorizationId} AND user_id = {caller.UserId}
                FOR NO KEY UPDATE
                """)
            .ToListAsync(attempt.Token)).SingleOrDefault();
        if (authorization is null)
        {
            return new Start(null, ErrorCodes.NotFound);
        }

        if (!authorization.DetailsHash.AsSpan().SequenceEqual(detailsHash))
        {
            return new Start(null, ErrorCodes.AuthorizationMismatch);
        }

        if (authorization.ConsumedAt is not null)
        {
            return new Start(await attempt.Db.Transactions.AsNoTracking()
                .SingleAsync(t => t.AuthorizationId == authorizationId, attempt.Token));
        }

        if (authorization.ExpiresAt <= time.GetDatabaseNow())
        {
            return new Start(null, ErrorCodes.AuthorizationExpired);
        }

        var hash = PaymentHash.Compute(
            authorization.Type,
            authorization.UserId,
            authorization.SourceAccountId,
            authorization.DestinationAccountId,
            authorization.Amount,
            authorization.Currency,
            authorization.Description);
        if (!hash.AsSpan().SequenceEqual(authorization.DetailsHash))
        {
            attempt.Db.AuditLogs.Add(AuditLog.Create(
                AuditActions.IntegrityCheckFailed, time.GetDatabaseNow(), caller.Origin, caller.UserId,
                (nameof(PaymentAuthorization), authorizationId)));
            await attempt.Db.SaveChangesAsync(attempt.Token);
            await attempt.CommitAsync();
            return new Start(null, ErrorCodes.IntegrityCheckFailed);
        }

        var (error, remainingAttempts) = await attempt.Services.GetRequiredService<PinCheck>().CheckAsync(
            () => attempt.CommitAsync(canRetry: false), caller.UserId, pin, caller.Origin, authorization.CreatedAt);
        if (error is not null)
        {
            return new Start(null, error, remainingAttempts);
        }

        // Yavaş hash'ten sonra tek an; süre kontrolü, consumed_at ve created_at bunu kullanır.
        var now = time.GetDatabaseNow();
        if (authorization.ExpiresAt <= now)
        {
            // Doğru PIN sayacı sıfırladı.
            await attempt.Db.SaveChangesAsync(attempt.Token);
            await attempt.CommitAsync();
            return new Start(null, ErrorCodes.AuthorizationExpired);
        }

        authorization.Consume(now);
        await attempt.Db.SaveChangesAsync(attempt.Token);
        for (var i = 0; i < ReferenceNumber.MaxAttempts; i++)
        {
            var transaction = new Transaction
            {
                Id = transactionId,
                ReferenceNumber = ReferenceNumber.Create(now),
                Type = authorization.Type,
                InitiatedByUserId = authorization.UserId,
                AuthorizationId = authorization.Id,
                RequestHash = authorization.DetailsHash,
                SourceAccountId = authorization.SourceAccountId,
                DestinationAccountId = authorization.DestinationAccountId,
                Amount = authorization.Amount,
                Currency = authorization.Currency,
                Description = authorization.Description,
                CreatedAt = now,
            };
            if (await InsertAsync(attempt, transaction, "reference_number"))
            {
                await attempt.CommitAsync();
                return new Start(transaction);
            }
        }

        return new Start(null, ErrorCodes.TemporarilyUnavailable);
    }

    // Anahtar çakışması INSERT'te ele alınır; numara çakışması transaction'ı bozar, TX1 yeniden başlar.
    private async Task<Start> StartDepositAsync(
        PaymentCaller caller, PaymentInput input, string idempotencyKey, Guid transactionId)
    {
        for (var i = 0; i < ReferenceNumber.MaxAttempts; i++)
        {
            try
            {
                return await runner.RunAsync(
                    attempt => DepositAsync(attempt, caller, input, idempotencyKey, transactionId),
                    CancellationToken.None);
            }
            catch (PostgresException e) when (
                e.SqlState == PostgresErrorCodes.UniqueViolation
                && e.ConstraintName == "uq_transactions_reference_number")
            {
            }
        }

        return new Start(null, ErrorCodes.TemporarilyUnavailable);
    }

    private async Task<Start> DepositAsync(
        TransactionAttempt attempt,
        PaymentCaller caller,
        PaymentInput input,
        string idempotencyKey,
        Guid transactionId)
    {
        var now = time.GetDatabaseNow();
        var transaction = new Transaction
        {
            Id = transactionId,
            ReferenceNumber = ReferenceNumber.Create(now),
            Type = TransactionType.Deposit,
            InitiatedByUserId = caller.UserId,
            IdempotencyKey = idempotencyKey,
            RequestHash = PaymentHash.Compute(
                TransactionType.Deposit, caller.UserId, null, input.AccountId, input.Amount, input.Currency,
                input.Description),
            DestinationAccountId = input.AccountId,
            Amount = input.Amount,
            Currency = input.Currency,
            Description = input.Description,
            CreatedAt = now,
        };
        if (await InsertAsync(attempt, transaction, "initiated_by_user_id, idempotency_key"))
        {
            await attempt.CommitAsync();
            return new Start(transaction);
        }

        // Ayrı sorgu: INSERT, kendi görüntüsünde olmayan bir satırla da çakışabilir.
        var existing = await attempt.Db.Transactions.AsNoTracking().SingleAsync(
            t => t.InitiatedByUserId == caller.UserId && t.IdempotencyKey == idempotencyKey, attempt.Token);
        return existing.RequestHash.AsSpan().SequenceEqual(transaction.RequestHash)
            ? new Start(existing)
            : new Start(null, ErrorCodes.IdempotencyKeyReused);
    }

    // conflictColumns SQL'e olduğu gibi eklenir; yalnızca sabit verin.
    private static async Task<bool> InsertAsync(
        TransactionAttempt attempt, Transaction transaction, string conflictColumns) =>
        await attempt.Db.Database.ExecuteSqlAsync(
            FormattableStringFactory.Create(
                $"{InsertTransaction} ON CONFLICT ({conflictColumns}) DO NOTHING",
                transaction.Id,
                transaction.ReferenceNumber,
                transaction.Type.ToString(),
                transaction.Status.ToString(),
                transaction.InitiatedByUserId,
                transaction.AuthorizationId,
                transaction.IdempotencyKey,
                transaction.RequestHash,
                transaction.HashVersion,
                transaction.SourceAccountId,
                transaction.DestinationAccountId,
                transaction.Amount,
                transaction.Currency,
                transaction.Description,
                transaction.CreatedAt),
            attempt.Token) == 1;

    private Task<Account?> FindAccountAsync(PaymentCaller caller, Guid id, CancellationToken ct) =>
        db.Accounts.AsNoTracking().SingleOrDefaultAsync(
            a => a.Id == id && a.Kind == AccountKind.Customer && a.CustomerId == caller.CustomerId, ct);

    // Yeni context ile kalıcı durum. İşlem yoksa veya okunamadıysa null.
    private async Task<TransactionDetails?> TryFindAsync(Guid id, PaymentCaller caller)
    {
        try
        {
            // Takılan sunucuda Npgsql komut süresini aşabilir; bırakılan okuma zararsız.
            return await FindAsync().WaitAsync(options.Value.CommandTimeout, time);
        }
        catch (Exception e) when (e.IsTemporary())
        {
            LogTemporary(logger, id, e.DescribeTypes(), e.FindServerError()?.SqlState);
            return null;
        }

        async Task<TransactionDetails?> FindAsync()
        {
            await using var scope = scopes.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<PaySyncDbContext>();
            context.Database.SetCommandTimeout(options.Value.CommandTimeout);
            var found = await context.Transactions.AsNoTracking()
                .Where(t => t.Id == id)
                .Select(t => new
                {
                    Transaction = t,
                    Source = context.Accounts.SingleOrDefault(a => a.Id == t.SourceAccountId),
                    Destination = context.Accounts.SingleOrDefault(a => a.Id == t.DestinationAccountId),
                    RecipientName = context.PaymentAuthorizations
                        .Where(a => a.Id == t.AuthorizationId)
                        .Select(a => a.RecipientMaskedName)
                        .SingleOrDefault(),
                })
                .SingleOrDefaultAsync();
            return found is null
                ? null
                : new TransactionDetails(
                    found.Transaction, View(found.Source, null), View(found.Destination, found.RecipientName));
        }

        TransactionAccount? View(Account? account, string? maskedName) =>
            account is null ? null
            : account.CustomerId == caller.CustomerId ? new TransactionAccount(account.AccountNumber)
            : new TransactionAccount($"********{account.AccountNumber[^4..]}", maskedName);
    }

    private static string Mask(string name) => $"{StringInfo.GetNextTextElement(name)}***";

    [LoggerMessage(
        LogLevel.Error, "Payment {TransactionId} hit a temporary failure ({ExceptionTypes}, SQLSTATE {SqlState}).")]
    private static partial void LogTemporary(
        ILogger logger, Guid transactionId, string exceptionTypes, string? sqlState);

    private sealed record Start(Transaction? Transaction, string? Error = null, int? RemainingAttempts = null);
}
