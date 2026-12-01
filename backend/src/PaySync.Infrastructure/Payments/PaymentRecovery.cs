using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PaySync.Domain.Common;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Payments;

// Çökmeden kalan Pending işlemleri başarısız yapar; para taşımaz.
internal sealed partial class PaymentRecovery(
    TransactionRunner runner,
    IOptions<PaymentOptions> options,
    TimeProvider time,
    ILogger<PaymentRecovery> logger) : BackgroundService
{
    /// <summary>Bir grubu sonuçlandırır ve sayısını döndürür.</summary>
    public Task<int> RecoverAsync(CancellationToken ct) => runner.RunAsync(
        async attempt =>
        {
            var now = time.GetDatabaseNow();
            var cutoff = now.AddSeconds(-options.Value.RecoveryAfterSeconds);
            // SKIP LOCKED çalışan TX2'yi atlar. PostgreSQL kilitlediği satırda durumu yeniden kontrol eder.
            var transactions = await attempt.Db.Transactions
                .FromSql(
                    $"""
                    SELECT * FROM transactions WHERE status = 'Pending' AND created_at <= {cutoff}
                    ORDER BY created_at, id LIMIT {options.Value.RecoveryBatchSize}
                    FOR NO KEY UPDATE SKIP LOCKED
                    """)
                .ToListAsync(attempt.Token);
            foreach (var transaction in transactions)
            {
                transaction.Fail(ErrorCodes.ProcessingTimeout, now);
            }

            await attempt.Db.SaveChangesAsync(attempt.Token);
            await attempt.CommitAsync();
            return transactions.Count;
        },
        ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.RecoveryIntervalSeconds), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var count = await RecoverAsync(stoppingToken);
                if (count > 0)
                {
                    LogRecovered(logger, count);
                }
            }
            // Sonraki tur durumu yeniden okur. Mesaj veri alıntılayabilir, loglanmaz.
            // Kapanışta da yakalanır: iptalin sarılmış hali host'a çökme gibi görünürdü.
            catch (Exception e)
            {
                if (!stoppingToken.IsCancellationRequested)
                {
                    LogFailed(logger, e.DescribeTypes(), e.FindServerError()?.SqlState);
                }
            }
        }
    }

    [LoggerMessage(LogLevel.Warning, "{Count} payment(s) took too long and were marked as failed.")]
    private static partial void LogRecovered(ILogger logger, int count);

    [LoggerMessage(LogLevel.Error, "Payment recovery failed ({ExceptionTypes}, SQLSTATE {SqlState}).")]
    private static partial void LogFailed(ILogger logger, string exceptionTypes, string? sqlState);
}
