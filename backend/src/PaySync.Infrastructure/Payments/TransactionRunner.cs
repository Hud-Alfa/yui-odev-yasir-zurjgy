using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Payments;

// Para akışının tek tekrar mekanizması: yalnızca deadlock'ta (40P01), her denemede yeni context ve transaction ile.
internal sealed class TransactionRunner(
    IServiceScopeFactory scopes, IOptions<PaymentOptions> options, TimeProvider time)
{
    // COMMIT'in sonucu bilinmiyorsa CommitUnknownException fırlatır; çağıran kalıcı durumu okumalı.
    public async Task<T> RunAsync<T>(Func<TransactionAttempt, Task<T>> work, CancellationToken ct)
    {
        for (var retry = 0; ; retry++)
        {
            var attempt = new TransactionAttempt(scopes.CreateAsyncScope(), options.Value, ct);
            try
            {
                await using (attempt)
                {
                    await attempt.BeginAsync();
                    return await work(attempt);
                }
            }
            // Temizlik hatası asıl hatayı gizleyebilir; bu yüzden istisna türüne değil bu duruma bakılır.
            catch (Exception e) when (attempt.IsCommitUnknown)
            {
                throw new CommitUnknownException(e);
            }
            catch (Exception e) when (
                attempt.CanRetry
                && retry < options.Value.DeadlockRetries
                && e.FindServerError()?.SqlState == PostgresErrorCodes.DeadlockDetected)
            {
            }

            var delay = options.Value.RetryDelayMilliseconds << retry;
            await Task.Delay(
                TimeSpan.FromMilliseconds(RandomNumberGenerator.GetInt32(delay, (delay * 3) + 1)), time, ct);
        }
    }
}

internal sealed class TransactionAttempt(AsyncServiceScope scope, PaymentOptions options, CancellationToken ct)
    : IAsyncDisposable
{
    private IDbContextTransaction? _transaction;

    public IServiceProvider Services => scope.ServiceProvider;

    public PaySyncDbContext Db => Services.GetRequiredService<PaySyncDbContext>();

    public CancellationToken Token => ct;

    public bool IsCommitUnknown { get; private set; }

    public bool CanRetry { get; private set; } = true;

    public async Task BeginAsync()
    {
        Db.Database.SetCommandTimeout(options.CommandTimeout);
        // Hata bütün transaction'ı geri alır; savepoint yalnızca fazladan gidiş geliş olurdu.
        Db.Database.AutoSavepointsEnabled = false;
        _transaction = await Db.Database.BeginTransactionAsync(ct);
        // SET LOCAL gibi: transaction ile biter, havuzdaki bağlantıda kalmaz.
        await Db.Database.ExecuteSqlAsync(
            $"SELECT set_config('lock_timeout', {$"{options.LockTimeoutMilliseconds}ms"}, true)", ct);
    }

    public async Task CommitAsync(bool canRetry = true)
    {
        CanRetry = canRetry;
        // EF'in komut süresi COMMIT'i kapsamaz.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(options.CommandTimeout);
        IsCommitUnknown = true;
        try
        {
            await _transaction!.CommitAsync(limit.Token);
        }
        catch (PostgresException e) when (IsRolledBack(e))
        {
            IsCommitUnknown = false;
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_transaction is not null)
            {
                await _transaction.DisposeAsync();
            }
        }
        finally
        {
            await scope.DisposeAsync();
        }
    }

    // Sunucunun bildirdiği hata COMMIT'in geri alındığını kanıtlar. İptal, kapanma ve bağlantı hataları
    // (57, 08, 40003, FATAL) kanıtlamaz: COMMIT kalıcı olduktan sonra da gelebilirler.
    private static bool IsRolledBack(PostgresException e) =>
        e.InvariantSeverity == "ERROR"
        && e.SqlState is not (['5', '7', ..] or ['0', '8', ..] or PostgresErrorCodes.StatementCompletionUnknown);
}
