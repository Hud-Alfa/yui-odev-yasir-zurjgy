using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace PaySync.IntegrationTests;

public class MigrationTests
{
    private const string OwnersSql =
        """
        SELECT relname || ' ' || relowner::regrole FROM pg_class
        WHERE relnamespace = 'public'::regnamespace AND relkind = 'r'
        UNION ALL
        SELECT proname || ' ' || proowner::regrole FROM pg_proc WHERE pronamespace = 'public'::regnamespace
        """;

    private static readonly string[] MigratedObjects =
    [
        "__EFMigrationsHistory paysync_migrator",
        "accounts paysync_migrator",
        "customers paysync_migrator",
        "guard_closed_account paysync_migrator",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrations_create_objects_owned_by_the_migrator_on_an_empty_database()
    {
        await using var database = await TestDatabase.CreateAsync(Ct);
        await using var context = database.CreateMigratorContext();
        Assert.Empty(await QueryAsync(database, OwnersSql));

        await context.Database.MigrateAsync(Ct);

        Assert.Equal(MigratedObjects, await OwnersAsync(database));
        Assert.Empty(await context.Database.GetPendingMigrationsAsync(Ct));
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Equal(
            [$"{MigratedDatabase.SystemAccountId} 000000000001 System TRY Active"],
            await QueryAsync(database, "SELECT concat_ws(' ', id, account_number, kind, currency, status) FROM accounts"));
    }

    [Fact]
    public async Task Down_removes_everything_and_up_works_again()
    {
        await using var database = await TestDatabase.CreateAsync(Ct);
        await using var context = database.CreateMigratorContext();
        await context.Database.MigrateAsync(Ct);

        await context.Database.MigrateAsync(Migration.InitialDatabase, Ct);
        Assert.Equal(["__EFMigrationsHistory paysync_migrator"], await OwnersAsync(database));

        await context.Database.MigrateAsync(Ct);
        Assert.Equal(MigratedObjects, await OwnersAsync(database));
    }

    [Fact]
    public async Task Bundle_migrates_an_empty_database_as_the_migrator()
    {
        await using var database = await TestDatabase.CreateAsync(Ct);

        var (exitCode, output) = await RunBundleAsync(database.MigratorConnection);

        Assert.True(exitCode == 0, output);
        Assert.Equal(MigratedObjects, await OwnersAsync(database));
        await using var context = database.CreateMigratorContext();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync(Ct));
        Assert.DoesNotContain(new NpgsqlConnectionStringBuilder(database.MigratorConnection).Password!, output);
    }

    [Fact]
    public async Task Bundle_fails_without_a_connection()
    {
        var (exitCode, _) = await RunBundleAsync(connection: null);

        Assert.NotEqual(0, exitCode);
    }

    private static async Task<(int ExitCode, string Output)> RunBundleAsync(string? connection)
    {
        var info = new ProcessStartInfo(
            Environment.GetEnvironmentVariable("PAYSYNC_TEST_BUNDLE")
                ?? throw new InvalidOperationException("PAYSYNC_TEST_BUNDLE is not set; run the tests through test.ps1."))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.Environment.Remove("PAYSYNC_MIGRATOR_CONNECTION");
        if (connection is not null)
        {
            info.Environment["PAYSYNC_MIGRATOR_CONNECTION"] = connection;
        }

        using var process = Process.Start(info)!;
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(Ct);
            var stderr = process.StandardError.ReadToEndAsync(Ct);
            await process.WaitForExitAsync(Ct).WaitAsync(TimeSpan.FromSeconds(60), Ct);
            return (process.ExitCode, await stdout + await stderr);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    // Sorted here because the database collation ignores the leading underscores.
    private static async Task<IEnumerable<string>> OwnersAsync(TestDatabase database) =>
        (await QueryAsync(database, OwnersSql)).Order(StringComparer.Ordinal);

    private static async Task<List<string>> QueryAsync(TestDatabase database, string sql)
    {
        await using var session = await RolledBackSession.OpenAsync(database.AdminConnection);
        return await session.QueryAsync(sql);
    }
}
