using System.Globalization;
using Npgsql;

namespace PaySync.IntegrationTests;

/// <summary>Raw SQL in one transaction, which is rolled back on dispose unless it was committed.</summary>
internal sealed class RolledBackSession : IAsyncDisposable
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;

    private RolledBackSession(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<RolledBackSession> OpenAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(Ct);
            return new RolledBackSession(connection, await connection.BeginTransactionAsync(Ct));
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async Task<int> ExecuteAsync(string sql)
    {
        await using var command = new NpgsqlCommand(sql, _connection, _transaction);
        return await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>Returns the first column of every row as text.</summary>
    public async Task<List<string>> QueryAsync(string sql)
    {
        await using var command = new NpgsqlCommand(sql, _connection, _transaction);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var rows = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture)!);
        }

        return rows;
    }

    /// <summary>Runs SQL that must fail. The savepoint keeps the session usable afterwards.</summary>
    public async Task<PostgresException> FailsAsync(string sql)
    {
        await ExecuteAsync("SAVEPOINT before_failure");
        var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(sql));
        await ExecuteAsync("ROLLBACK TO SAVEPOINT before_failure");
        return error;
    }

    /// <summary>Runs the deferred triggers too, so it can fail.</summary>
    public Task CommitAsync() => _transaction.CommitAsync(Ct);

    /// <summary>Waits until one other session waits for a lock of this one.</summary>
    public async Task WaitForBlockedAsync()
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (await QueryAsync(
            """
            SELECT count(*) FROM pg_locks l
            WHERE NOT l.granted AND pg_backend_pid() = ANY (pg_blocking_pids(l.pid))
            """) is not ["1"])
        {
            Assert.True(DateTime.UtcNow < deadline, "The request did not wait for the lock.");
            await Task.Delay(50, Ct);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
