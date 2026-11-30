using System.Net;
using Npgsql;

namespace PaySync.IntegrationTests;

public sealed class CreateAdminTests(AuthDatabase db) : IClassFixture<AuthDatabase>
{
    private const string Email = "o'neil+admin@example.test";
    private const string Password = "a-long-enough-secret";
    private const string CountSql =
        "SELECT (SELECT count(*) FROM users) || ' ' || (SELECT count(*) FROM audit_logs)";

    [Fact]
    public async Task Command_creates_one_admin_who_can_log_in()
    {
        var rejected = await RunAsync("short");
        Assert.Equal(1, rejected.ExitCode);
        Assert.Contains("PasswordTooShort", rejected.Output);
        Assert.Equal(1, (await RunAsync(password: null)).ExitCode);
        Assert.Equal(1, (await RunAsync(new string('x', 64) + new string('y', 65))).ExitCode);
        Assert.Equal(1, (await RunAsync(Password, email: "not an email")).ExitCode);

        await db.ExecuteAsync("REVOKE INSERT ON audit_logs FROM paysync_app");
        var unaudited = await RunAsync(Password);
        await db.ExecuteAsync("GRANT INSERT ON audit_logs TO paysync_app");
        Assert.Equal(1, unaudited.ExitCode);
        Assert.Contains("42501", unaudited.Output);
        Assert.Equal(["0 0"], await db.QueryAsync(CountSql));

        var created = await RunAsync(Password);
        Assert.True(created.ExitCode == 0, created.Output);
        Assert.Equal(
            [$"{Email} Admin true true AdminCreated"],
            await db.QueryAsync(
                """
                SELECT concat_ws(' ', u.email, u.role, (u.customer_id IS NULL)::text, u.lockout_enabled::text, a.action)
                FROM users u JOIN audit_logs a ON a.entity_id = u.id AND a.actor_user_id IS NULL
                """));

        var second = await RunAsync(Password, email: "second@example.test");
        Assert.Equal(1, second.ExitCode);
        Assert.Contains("AdminAlreadyExists", second.Output);
        Assert.Equal(["1 1"], await db.QueryAsync(CountSql));

        using var api = await ApiClient.StartAsync(db.AppConnection);
        using var http = new HttpClient { BaseAddress = api.BaseAddress };
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.LoginAsync(Email, "wrong password")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.LoginAsync(Email, Password)).StatusCode);
    }

    [Fact]
    public async Task Command_does_not_print_the_connection_string()
    {
        var (exitCode, output) = await RunAsync(
            Password, connection: "Host=127.0.0.1;Password=top-secret;top-secret-tail=1");

        Assert.Equal(1, exitCode);
        Assert.Contains(nameof(ArgumentException), output);
        Assert.DoesNotContain("top-secret", output);
    }

    private async Task<(int ExitCode, string Output)> RunAsync(
        string? password, string email = Email, string? connection = null)
    {
        var result = await ApiProcess.RunToExitAsync(
            connection ?? db.AppConnection,
            ["create-admin"],
            // The command signs no tokens, so it must work without the key.
            ("Jwt__SigningKey", null),
            ("PAYSYNC_ADMIN_EMAIL", email),
            ("PAYSYNC_ADMIN_PASSWORD", password));
        if (password is not null)
        {
            Assert.DoesNotContain(password, result.Output);
        }

        Assert.DoesNotContain(new NpgsqlConnectionStringBuilder(db.AppConnection).Password!, result.Output);
        return result;
    }
}
