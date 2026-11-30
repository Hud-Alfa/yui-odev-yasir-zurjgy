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
        "audit_logs paysync_migrator",
        "customers paysync_migrator",
        "guard_closed_account paysync_migrator",
        "pin_credentials paysync_migrator",
        "reject_mutation paysync_migrator",
        "sessions paysync_migrator",
        "user_claims paysync_migrator",
        "user_logins paysync_migrator",
        "user_tokens paysync_migrator",
        "users paysync_migrator",
        "verification_codes paysync_migrator",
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
    public async Task Second_migration_upgrades_a_database_that_has_the_first_one()
    {
        await using var database = await TestDatabase.CreateAsync(Ct);
        await using var context = database.CreateMigratorContext();
        await context.Database.MigrateAsync("CustomersAccounts", Ct);
        Assert.Equal(4, (await OwnersAsync(database)).Count());
        await context.Database.ExecuteSqlRawAsync(Rows.Customer(), Ct);
        await context.Database.ExecuteSqlRawAsync(Rows.Account(), Ct);

        await context.Database.MigrateAsync(Ct);

        Assert.Equal(MigratedObjects, await OwnersAsync(database));
        Assert.Equal(["1"], await QueryAsync(database, "SELECT count(*) FROM customers"));
        Assert.Equal(["2"], await QueryAsync(database, "SELECT count(*) FROM accounts"));
        await context.Database.ExecuteSqlRawAsync(Rows.User(), Ct);
    }

    [Fact]
    public async Task Second_migration_creates_only_the_planned_indexes()
    {
        await using var database = await TestDatabase.CreateAsync(Ct);
        await using var context = database.CreateMigratorContext();
        await context.Database.MigrateAsync(Ct);

        Assert.Equal(
            [
                "audit_logs pk_audit_logs",
                "customers ix_customers_status_created_at_id",
                "customers pk_customers",
                "customers uq_customers_customer_number",
                "pin_credentials pk_pin_credentials",
                "sessions pk_sessions",
                "user_claims ix_user_claims_user_id",
                "user_claims pk_user_claims",
                "user_logins ix_user_logins_user_id",
                "user_logins pk_user_logins",
                "user_tokens pk_user_tokens",
                "users pk_users",
                "users uq_users_customer_id",
                "users uq_users_normalized_email",
                "users uq_users_normalized_user_name",
                "verification_codes ix_verification_codes_user_id_purpose_created_at",
                "verification_codes pk_verification_codes",
                "verification_codes uq_verification_codes_active",
            ],
            (await QueryAsync(
                database,
                """
                SELECT tablename || ' ' || indexname FROM pg_indexes
                WHERE schemaname = 'public' AND tablename NOT IN ('accounts', '__EFMigrationsHistory')
                """)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Second_migration_restricts_deletes_and_fixes_the_search_path_of_its_function()
    {
        await using var database = await TestDatabase.CreateAsync(Ct);
        await using var context = database.CreateMigratorContext();
        await context.Database.MigrateAsync(Ct);

        // 'r' is ON DELETE RESTRICT.
        Assert.Equal(["r"], await QueryAsync(
            database, "SELECT DISTINCT confdeltype::text FROM pg_constraint WHERE contype = 'f'"));
        Assert.Equal(["search_path=pg_catalog, pg_temp"], await QueryAsync(
            database, "SELECT array_to_string(proconfig, ';') FROM pg_proc WHERE proname = 'reject_mutation'"));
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

        return await ProcessRunner.RunAsync(info);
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
