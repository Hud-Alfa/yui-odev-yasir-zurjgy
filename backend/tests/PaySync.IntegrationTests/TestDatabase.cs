using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaySync.Infrastructure.Persistence;

namespace PaySync.IntegrationTests;

internal sealed class TestDatabase : IAsyncDisposable
{
    private readonly string _name = $"paysync_test_{Guid.NewGuid():N}";

    private TestDatabase()
    {
        AdminConnection = ConnectionTo(_name, "PAYSYNC_TEST_ADMIN_CONNECTION");
        MigratorConnection = ConnectionTo(_name, "PAYSYNC_TEST_MIGRATOR_CONNECTION");
        AppConnection = ConnectionTo(_name, "PAYSYNC_TEST_APP_CONNECTION");
    }

    public string AdminConnection { get; }

    public string MigratorConnection { get; }

    public string AppConnection { get; }

    private static string ServerConnection => ConnectionTo("postgres", "PAYSYNC_TEST_ADMIN_CONNECTION");

    public static async Task<TestDatabase> CreateAsync(CancellationToken ct)
    {
        var database = new TestDatabase();
        try
        {
            await ExecuteAsync(ServerConnection, $"CREATE DATABASE {database._name}", ct);
            var privileges = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "02-database.sql"), ct);
            await ExecuteAsync(database.AdminConnection, privileges, ct);
            return database;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    public static string ConnectionTo(string database, string variable)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"{variable} is not set; run the tests through test.ps1.");
        }

        // Havuzsuz, hiçbir boşta bağlantı veritabanından uzun yaşamasın.
        return new NpgsqlConnectionStringBuilder(value) { Database = database, Pooling = false }.ConnectionString;
    }

    public PaySyncDbContext CreateMigratorContext() =>
        new(new DbContextOptionsBuilder<PaySyncDbContext>().UseNpgsql(MigratorConnection).Options);

    // Test token'ı yok: test iptal edilince de temizlik çalışmalı. FORCE, bir Api sürecinin hâlâ tuttuğu bağlantıları da kapatır.
    public async ValueTask DisposeAsync() =>
        await ExecuteAsync(ServerConnection, $"DROP DATABASE IF EXISTS {_name} WITH (FORCE)", CancellationToken.None);

    private static async Task ExecuteAsync(string connectionString, string sql, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }
}
