using System.Data.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace PaySync.Infrastructure.Persistence;

internal sealed partial class DatabaseHealthCheck(IConfiguration configuration, ILogger<DatabaseHealthCheck> logger)
    : IHealthCheck
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            // Npgsql kendi zaman aşımlarını ve token'ı aşabilir: takılan sunucuda sorgu iptali için açtığı
            // bağlantıyı da bekler. Terk edilen ping zararsız; hiçbir şey paylaşmaz ve aşağıdaki ayarlarla sınırlı.
            await PingAsync(configuration.GetConnectionString("PaySync")).WaitAsync(Limit, cancellationToken);
            return HealthCheckResult.Healthy();
        }
        // Vazgeçen çağıran veritabanı hakkında bir şey söylemez. Başka her istisna yine de burada
        // durmalı, çünkü health check servisi yakaladığını tam loglar.
        catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Ayrıştırıcı hataları bağlantı dizesinin parçalarını alıntılar; ne mesaj ne istisna loglanır veya döndürülür.
            LogUnavailable(logger, e.GetType().Name, (e as DbException)?.SqlState);
            return HealthCheckResult.Unhealthy();
        }
    }

    private static async Task PingAsync(string? connectionString)
    {
        // Farklı ayarlar ayrı havuz demek; bu herkese açık endpoint uygulamanın bağlantılarını tüketemez.
        var settings = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Timeout = 2,
            CommandTimeout = 2,
            MinPoolSize = 0,
            MaxPoolSize = 5,
        };
        await using var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT 1", connection);
        await command.ExecuteScalarAsync();
    }

    [LoggerMessage(LogLevel.Error, "Database is not reachable ({ExceptionType}, SQLSTATE {SqlState}).")]
    private static partial void LogUnavailable(ILogger logger, string exceptionType, string? sqlState);
}
