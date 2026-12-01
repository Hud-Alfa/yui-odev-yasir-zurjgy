using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using PaySync.Api;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Persistence;

namespace PaySync.IntegrationTests;

// Hosts the real services and pipeline of the Api in this process, to reach its services and
// clock. No product endpoint is for admins only, returns the claims or can be called often
// without side effects, so the tests for these add endpoints that exist only here.
public sealed class AuthPipelineTests(AuthDatabase db) : IClassFixture<AuthDatabase>, IAsyncLifetime
{
    private const int UserLimit = 2;

    private readonly LogCatcher _log = new();
    private readonly Clock _clock = new();

    private WebApplication _app = null!;
    private HttpClient _http = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        // MVC looks for the controllers in the assembly with this name.
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { ApplicationName = typeof(ApiSetup).Assembly.GetName().Name });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:PaySync"] = db.AppConnection,
            ["Jwt:Issuer"] = TestJwt.Issuer,
            ["Jwt:Audience"] = TestJwt.Audience,
            ["Jwt:SigningKey"] = TestJwt.Key,
            ["CodeKeys:ActiveId"] = "k1",
            ["CodeKeys:Keys:k1"] = TestKeys.Code,
            ["PinKeys:ActiveId"] = "k1",
            ["PinKeys:Keys:k1"] = TestKeys.Pin,
            ["Smtp:Host"] = "127.0.0.1",
            ["Smtp:From"] = "no-reply@example.test",
            ["RateLimits:PerUserPerMinute"] = $"{UserLimit}",
        });
        builder.Services.AddSingleton<TimeProvider>(_clock);
        builder.AddApi();
        // Not ClearProviders: without any logger ASP.NET Core starts no activity and has no trace ID.
        builder.Logging.SetMinimumLevel(LogLevel.Critical);
        builder.Logging.AddProvider(_log).AddFilter<LogCatcher>(null, LogLevel.Warning);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();
        _app.UseApi();
        _app.MapGet("/api/test/claims", (ClaimsPrincipal user) =>
            string.Join('\n', user.Claims.Select(c => $"{c.Type}={c.Value}"))).RequireAuthorization();
        _app.MapGet("/api/test/admin", () => "ok").RequireAuthorization(policy => policy.RequireRole("Admin"));
        _app.MapGet("/api/test/limited", () => "ok").RequireAuthorization().RequireRateLimiting("per-user");
        await _app.StartAsync(Ct);
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.Single()) };
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Role_and_customer_come_from_the_database_and_not_from_the_token()
    {
        var customer = await db.AddCustomerAsync(CustomerStatus.Active);
        var sessionId = await db.AddSessionAsync(customer);
        // Signed with the real key, so only the database can contradict it.
        var token = TestJwt.Create(new(TestJwt.Claims(customer.Id, sessionId))
        {
            ["role"] = "Admin",
            [ClaimTypes.Role] = "Admin",
            ["customer_id"] = Guid.CreateVersion7(),
        });

        await (await _http.SendAsync(HttpMethod.Get, "/api/test/admin", token))
            .AssertProblemAsync(HttpStatusCode.Forbidden, "FORBIDDEN");

        var claims = await _http.SendAsync(HttpMethod.Get, "/api/test/claims", token);
        Assert.Equal("no-store", claims.Headers.CacheControl?.ToString());
        Assert.Equal(
            [$"sub={customer.Id}", $"sid={sessionId}", "role=Customer", $"customer_id={customer.CustomerId}"],
            (await claims.Content.ReadAsStringAsync(Ct)).Split('\n'));
    }

    [Fact]
    public async Task Admin_is_let_in_by_the_role_in_the_database()
    {
        var token = await db.AddTokenAsync(await db.AddAdminAsync());

        Assert.Equal(
            HttpStatusCode.OK, (await _http.SendAsync(HttpMethod.Get, "/api/test/admin", token)).StatusCode);
    }

    [Fact]
    public async Task User_limit_counts_each_authenticated_user_separately()
    {
        var first = await db.AddCustomerAsync(CustomerStatus.Active);
        var second = await db.AddCustomerAsync(CustomerStatus.Active);

        // Not counted: these never get past authentication.
        for (var i = 0; i <= UserLimit; i++)
        {
            await (await GetLimitedAsync(token: null)).AssertProblemAsync(HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        }

        // Every request has its own session, so the limit cannot be per session.
        for (var i = 0; i < UserLimit; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await GetLimitedAsync(await db.AddTokenAsync(first))).StatusCode);
        }

        var rejected = await GetLimitedAsync(await db.AddTokenAsync(first));
        await rejected.AssertProblemAsync(HttpStatusCode.TooManyRequests, "RATE_LIMITED");
        Assert.NotNull(rejected.Headers.RetryAfter);
        // Same address, other user.
        Assert.Equal(HttpStatusCode.OK, (await GetLimitedAsync(await db.AddTokenAsync(second))).StatusCode);
    }

    [Fact]
    public async Task Password_check_gives_up_on_the_lock_and_counts_nothing()
    {
        var customer = await db.AddCustomerAsync(CustomerStatus.Active);
        var token = await db.AddTokenAsync(customer);
        await using (var blocker = await db.OpenAsync())
        {
            await blocker.ExecuteAsync($"UPDATE users SET lockout_enabled = true WHERE id = '{customer.Id}'");

            await AssertGivesUpAsync(_http.LoginAsync(customer.Email!, "wrong password"));
            await AssertGivesUpAsync(_http.RequestPinCodeAsync(token, "wrong password"));

            async Task AssertGivesUpAsync(Task<HttpResponseMessage> request)
            {
                await blocker.WaitForBlockedAsync();
                // The command timeout of Npgsql would end the wait after 30 seconds.
                Assert.InRange(_clock.EndLastTimer(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(29));
                var response = await request.WaitAsync(TimeSpan.FromSeconds(10), Ct);
                await response.AssertProblemAsync(HttpStatusCode.ServiceUnavailable, "TEMPORARILY_UNAVAILABLE");
            }
        }

        Assert.Equal(["0"], await db.QueryAsync($"SELECT access_failed_count FROM users WHERE id = '{customer.Id}'"));
        Assert.Empty(await db.QueryAsync($"SELECT action FROM audit_logs WHERE entity_id = '{customer.Id}'"));
        Assert.Contains("Request failed (NpgsqlException > TimeoutException", _log.Output);
        Assert.DoesNotContain("canceling statement", _log.Output);
    }

    // EF logs this event only for the synchronous call. Its asynchronous code, which the Api
    // uses, returns the task without waiting for it and so never sees the error. This checks the
    // setting that keeps the message out of the log if that changes.
    [Fact]
    public async Task Failed_synchronous_update_does_not_log_the_message_of_the_database()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PaySyncDbContext>();

        var error = Assert.Throws<PostgresException>(
            () => context.AuditLogs.ExecuteUpdate(s => s.SetProperty(a => a.Action, "changed")));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        Assert.Contains(nameof(RelationalEventId.CommandError), _log.Output);
        Assert.DoesNotContain(error.MessageText, _log.Output);
    }

    private Task<HttpResponseMessage> GetLimitedAsync(string? token) =>
        _http.SendAsync(HttpMethod.Get, "/api/test/limited", token);

    /// <summary>The system clock, but a test can end a timer early.</summary>
    private sealed class Clock : TimeProvider
    {
        private (TimerCallback Callback, object? State, TimeSpan DueTime)? _last;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _last = (callback, state, dueTime);
            return base.CreateTimer(callback, state, dueTime, period);
        }

        /// <summary>Returns how long the timer was meant to run.</summary>
        public TimeSpan EndLastTimer()
        {
            Assert.NotNull(_last);
            var (callback, state, dueTime) = _last.Value;
            _last = null;
            callback(state);
            return dueTime;
        }
    }
}
