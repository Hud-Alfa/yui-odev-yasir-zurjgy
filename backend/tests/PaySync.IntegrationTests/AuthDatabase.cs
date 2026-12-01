using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PaySync.Domain.Customers;
using PaySync.Domain.Users;
using PaySync.Infrastructure.Identity;

namespace PaySync.IntegrationTests;

/// <summary>
/// A migrated database for tests that commit. It adds users and sessions as the owner, so a
/// test does not have to go through registration and approval.
/// </summary>
public sealed class AuthDatabase : IAsyncLifetime
{
    public const string Password = "correct horse battery";

    private static readonly PasswordHasher<User> s_hasher =
        new(Options.Create(new PasswordHasherOptions { IterationCount = 220_000 }));

    private static int s_customerNumber = 1_000_000_000;

    private TestDatabase? _database;

    /// <summary>Connects as paysync_app, like the Api does.</summary>
    public string AppConnection => Database.AppConnection;

    private TestDatabase Database => _database ?? throw new InvalidOperationException("Not initialized.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await TestDatabase.CreateAsync(Ct);
        await using var context = _database.CreateMigratorContext();
        await context.Database.MigrateAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var context = Database.CreateMigratorContext();
        await context.Database.ExecuteSqlRawAsync(sql, Ct);
    }

    internal async Task<List<string>> QueryAsync(string sql)
    {
        await using var session = await RolledBackSession.OpenAsync(Database.MigratorConnection);
        return await session.QueryAsync(sql);
    }

    internal Task<RolledBackSession> OpenAsync() => RolledBackSession.OpenAsync(Database.MigratorConnection);

    internal Task<User> AddAdminAsync() => AddUserAsync(UserRole.Admin, customerId: null, emailConfirmed: true);

    internal async Task<User> AddCustomerAsync(CustomerStatus status, bool emailConfirmed = true)
    {
        var now = DateTimeOffset.UtcNow;
        var customer = new Customer
        {
            Id = Guid.CreateVersion7(),
            CustomerNumber = $"{Interlocked.Increment(ref s_customerNumber)}",
            FirstName = "Ada",
            LastName = "Yilmaz",
            Status = status,
            CreatedAt = now,
            UpdatedAt = now,
        };
        await using (var context = Database.CreateMigratorContext())
        {
            context.Customers.Add(customer);
            await context.SaveChangesAsync(Ct);
        }

        var user = await AddUserAsync(UserRole.Customer, customer.Id, emailConfirmed);
        await ExecuteAsync($"INSERT INTO pin_credentials (user_id) VALUES ('{user.Id}')");
        return user;
    }

    internal async Task<Guid> AddSessionAsync(User user, TimeSpan? expiresIn = null)
    {
        var now = DateTimeOffset.UtcNow;
        var session = new Session
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            CreatedAt = now.AddHours(-1),
            ExpiresAt = now + (expiresIn ?? TimeSpan.FromMinutes(10)),
        };
        await using var context = Database.CreateMigratorContext();
        context.Sessions.Add(session);
        await context.SaveChangesAsync(Ct);
        return session.Id;
    }

    /// <summary>A valid token with its own session.</summary>
    internal async Task<string> AddTokenAsync(User user) =>
        TestJwt.Create(TestJwt.Claims(user.Id, await AddSessionAsync(user)));

    internal Task SetPinAsync(User customer, string pin)
    {
        var mac = TestKeys.ComputeMac(TestKeys.Pin, "pin-v1", "k1", $"{customer.Id}", pin);
        return ExecuteAsync(
            $"""
            UPDATE pin_credentials
            SET pin_hash = '{s_hasher.HashPassword(null!, Convert.ToBase64String(mac))}', pin_key_id = 'k1', changed_at = now()
            WHERE user_id = '{customer.Id}'
            """);
    }

    /// <summary>Adds an account with a balance of 0, and returns its ID.</summary>
    internal async Task<Guid> AddAccountAsync(User customer)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(Rows.Account(
            ("id", $"'{id}'"),
            ("account_number", $"'9{Interlocked.Increment(ref s_customerNumber):D11}'"),
            ("customer_id", $"'{customer.CustomerId}'")));
        return id;
    }

    private async Task<User> AddUserAsync(UserRole role, Guid? customerId, bool emailConfirmed)
    {
        var id = Guid.CreateVersion7();
        var email = $"{id:N}@example.test";
        var user = new User
        {
            Id = id,
            Role = role,
            CustomerId = customerId,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = emailConfirmed,
            PasswordHash = s_hasher.HashPassword(null!, Password),
            SecurityStamp = Guid.NewGuid().ToString(),
            LockoutEnabled = true,
        };
        await using var context = Database.CreateMigratorContext();
        context.Users.Add(user);
        await context.SaveChangesAsync(Ct);
        return user;
    }
}
