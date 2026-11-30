using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PaySync.Domain.Customers;
using PaySync.Domain.Users;
using PaySync.Infrastructure;
using PaySync.Infrastructure.Identity;
using PaySync.Infrastructure.Persistence;

namespace PaySync.IntegrationTests;

// Uses the services exactly as AddInfrastructure registers them, as paysync_app.
public sealed class IdentityStoreTests(AuthDatabase db) : IClassFixture<AuthDatabase>
{
    private static readonly string[] UpdatableColumns =
    [
        "access_failed_count", "concurrency_stamp", "email_confirmed", "lockout_enabled", "lockout_end",
        "password_hash", "phone_number", "phone_number_confirmed", "security_stamp", "two_factor_enabled",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Identity_update_leaves_out_the_columns_the_app_role_may_not_change()
    {
        var customer = await db.AddCustomerAsync(CustomerStatus.Active);
        var identity = $"SELECT concat_ws(' ', role, customer_id, user_name, normalized_user_name, email, normalized_email) FROM users WHERE id = '{customer.Id}'";
        var before = await db.QueryAsync(identity);
        var commands = new List<string>();
        await using var provider = CreateServices(commands);
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PaySyncDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = (await users.FindByIdAsync(customer.Id.ToString()))!;
        commands.Clear();

        // Tries to change everything that must stay as it is, next to a change that is allowed.
        user.UserName = user.Email = "changed@example.test";
        context.Entry(user).Property(u => u.Role).CurrentValue = UserRole.Admin;
        context.Entry(user).Property(u => u.CustomerId).CurrentValue = null;
        user.EmailConfirmed = true;
        var result = await users.UpdateAsync(user);

        Assert.True(result.Succeeded, string.Join(',', result.Errors.Select(e => e.Code)));
        var update = Assert.Single(commands, c => c.Contains("UPDATE users"));
        TestContext.Current.TestOutputHelper?.WriteLine(update);
        var set = Regex.Match(update, @"UPDATE users SET (.+?)\s+WHERE id = @\w+ AND concurrency_stamp = @\w+", RegexOptions.Singleline);
        Assert.True(set.Success, update);
        Assert.Equal(
            UpdatableColumns,
            set.Groups[1].Value.Split(',').Select(a => a.Split('=')[0].Trim()).Order(StringComparer.Ordinal));
        Assert.Equal(before, await db.QueryAsync(identity));
        Assert.Equal(["true"], await db.QueryAsync($"SELECT email_confirmed::text FROM users WHERE id = '{customer.Id}'"));
    }

    [Fact]
    public async Task Runtime_model_matches_the_migrations()
    {
        await using var provider = CreateServices([]);
        await using var scope = provider.CreateAsyncScope();

        // IdentityOptions can change the model, and the migrations are created without them.
        Assert.False(scope.ServiceProvider.GetRequiredService<PaySyncDbContext>().Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Password_hash_is_pbkdf2_hmac_sha512_with_220000_iterations()
    {
        await using var provider = CreateServices([]);
        await using var scope = provider.CreateAsyncScope();

        var hash = Convert.FromBase64String(
            scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>().HashPassword(null!, AuthDatabase.Password));

        // Layout: format 1, PRF, iterations, salt length, salt, subkey.
        Assert.Equal(1, hash[0]);
        Assert.Equal(220_000u, BinaryPrimitives.ReadUInt32BigEndian(hash.AsSpan(5)));
        Assert.Equal(16u, BinaryPrimitives.ReadUInt32BigEndian(hash.AsSpan(9)));
        // Computed again without Identity, so the algorithm is not just a number in the header.
        var subkey = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(AuthDatabase.Password), hash.AsSpan(13, 16), 220_000, HashAlgorithmName.SHA512, hash.Length - 29);
        Assert.Equal(32, subkey.Length);
        Assert.Equal(subkey, hash[29..]);
    }

    private ServiceProvider CreateServices(List<string> commands)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection([new("ConnectionStrings:PaySync", db.AppConnection)])
            .Build());
        services.AddLogging();
        services.AddInfrastructure();
        services.ConfigureDbContext<PaySyncDbContext>(
            options => options.LogTo(commands.Add, [RelationalEventId.CommandExecuted], LogLevel.Information));
        return services.BuildServiceProvider(validateScopes: true);
    }
}
