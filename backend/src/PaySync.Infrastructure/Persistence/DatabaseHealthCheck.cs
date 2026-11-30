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
            // Npgsql can outlast its own timeouts and the token: on a hung server it also waits
            // for the connection it opens to cancel the query. An abandoned ping is harmless,
            // it shares nothing and is bounded by the settings below.
            await PingAsync(configuration.GetConnectionString("PaySync")).WaitAsync(Limit, cancellationToken);
            return HealthCheckResult.Healthy();
        }
        // A caller that gave up says nothing about the database. Any other exception must stop
        // here even then, because the health check service logs what it catches in full.
        catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Parser errors quote parts of the connection string, so neither the message nor
            // the exception itself is logged or returned.
            LogUnavailable(logger, e.GetType().Name, (e as DbException)?.SqlState);
            return HealthCheckResult.Unhealthy();
        }
    }

    private static async Task PingAsync(string? connectionString)
    {
        // Different settings mean a separate pool, so this public endpoint cannot use up the
        // connections of the application.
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
