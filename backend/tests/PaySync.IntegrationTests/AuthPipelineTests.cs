using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PaySync.Api;
using PaySync.Domain.Customers;

namespace PaySync.IntegrationTests;

// No product endpoint needs a role or the per-user limit yet. These tests host the real
// services and pipeline of the Api and add endpoints that exist only here.
public sealed class AuthPipelineTests(AuthDatabase db) : IClassFixture<AuthDatabase>, IAsyncLifetime
{
    private const int UserLimit = 2;

    private WebApplication _app = null!;
    private HttpClient _http = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:PaySync"] = db.AppConnection,
            ["Jwt:Issuer"] = TestJwt.Issuer,
            ["Jwt:Audience"] = TestJwt.Audience,
            ["Jwt:SigningKey"] = TestJwt.Key,
            ["RateLimits:PerUserPerMinute"] = $"{UserLimit}",
        });
        builder.AddApi();
        // Not ClearProviders: without any logger ASP.NET Core starts no activity and has no trace ID.
        builder.Logging.SetMinimumLevel(LogLevel.Critical);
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

    private Task<HttpResponseMessage> GetLimitedAsync(string? token) =>
        _http.SendAsync(HttpMethod.Get, "/api/test/limited", token);
}
