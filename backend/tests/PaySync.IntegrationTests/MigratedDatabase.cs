using Microsoft.EntityFrameworkCore;

namespace PaySync.IntegrationTests;

/// <summary>
/// A migrated database with one customer, account, user, session and audit record, shared by the tests of a class.
/// Tests run inside transactions that are rolled back, so they do not affect each other.
/// </summary>
public sealed class MigratedDatabase : IAsyncLifetime
{
    public const string CustomerId = "019acf00-0000-7000-8000-0000000000c1";
    public const string AccountId = "019acf00-0000-7000-8000-0000000000a1";
    public const string UserId = "019acf00-0000-7000-8000-0000000000f1";
    public const string SystemAccountId = "019acf00-0000-7000-8000-000000000001";

    private TestDatabase? _database;

    private TestDatabase Database => _database ?? throw new InvalidOperationException("Not initialized.");

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        _database = await TestDatabase.CreateAsync(ct);
        await using var context = _database.CreateMigratorContext();
        await context.Database.MigrateAsync(ct);
        await context.Database.ExecuteSqlRawAsync(Rows.Customer(), ct);
        await context.Database.ExecuteSqlRawAsync(Rows.Account(), ct);
        await context.Database.ExecuteSqlRawAsync(Rows.User(), ct);
        await context.Database.ExecuteSqlRawAsync(Rows.Session(), ct);
        await context.Database.ExecuteSqlRawAsync(Rows.AuditLog(), ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    internal Task<RolledBackSession> AsMigratorAsync() => RolledBackSession.OpenAsync(Database.MigratorConnection);

    internal Task<RolledBackSession> AsAppAsync() => RolledBackSession.OpenAsync(Database.AppConnection);
}
