using System.Net;
using System.Text.Json;
using PaySync.Domain.Customers;

namespace PaySync.IntegrationTests;

[Collection(CustomerTestGroup.Name)]
public sealed class AccessTests(CodeFixture fixture)
{
    private const string Profile = """{"firstName":"Eve","lastName":"Eve","version":1}""";
    private const string Reason = """{"reason":"Because"}""";

    private readonly AuthDatabase _db = fixture.Database;
    private readonly HttpClient _http = fixture.Http;

    [Theory]
    [InlineData("GET", "customers", null, true)]
    [InlineData("GET", "customers/{customer}", null, false)]
    [InlineData("PUT", "customers/{customer}", Profile, false)]
    [InlineData("POST", "customers/{customer}/approve", null, true)]
    [InlineData("POST", "customers/{customer}/reject", Reason, true)]
    [InlineData("POST", "customers/{customer}/suspend", Reason, true)]
    [InlineData("POST", "customers/{customer}/reactivate", Reason, true)]
    [InlineData("POST", "customers/{customer}/accounts", """{"currency":"TRY"}""", false)]
    [InlineData("GET", "customers/{customer}/accounts", null, false)]
    [InlineData("GET", "accounts/{account}", null, false)]
    [InlineData("GET", "accounts/{account}/transactions", null, false)]
    [InlineData("PATCH", "accounts/{account}/status", """{"status":"Passive","reason":"Because"}""", true)]
    [InlineData("GET", "reports/accounts/{account}/movements?from=2026-01-01&to=2026-01-02", null, false)]
    [InlineData("GET", "reports/summary?from=2026-01-01&to=2026-01-02", null, true)]
    [InlineData("GET", "reports/periods?from=2026-01-01&to=2026-01-02&granularity=Daily", null, true)]
    [InlineData("GET", "reports/transaction-stats?from=2026-01-01&to=2026-01-02", null, true)]
    public async Task Records_are_only_for_their_owner_and_admins(string method, string path, string? body, bool adminOnly)
    {
        var owner = await _db.AddCustomerAsync(CustomerStatus.Active);
        var account = await _db.AddAccountAsync(owner);
        var other = await _db.AddTokenAsync(await _db.AddCustomerAsync(CustomerStatus.Active));
        var admin = await _db.AddTokenAsync(await _db.AddAdminAsync());

        await AssertAsync(null, owner.CustomerId, account, HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        if (adminOnly)
        {
            await AssertAsync(
                await _db.AddTokenAsync(owner), owner.CustomerId, account, HttpStatusCode.Forbidden, "FORBIDDEN");
        }
        else
        {
            await AssertAsync(other, owner.CustomerId, account, HttpStatusCode.NotFound, "NOT_FOUND");
            await AssertAsync(
                other, Guid.NewGuid(), Guid.Parse(MigratedDatabase.SystemAccountId), HttpStatusCode.NotFound, "NOT_FOUND");
        }

        if (path.Contains('{'))
        {
            await AssertAsync(admin, Guid.NewGuid(), Guid.NewGuid(), HttpStatusCode.NotFound, "NOT_FOUND");
            await AssertAsync(
                admin, Guid.NewGuid(), Guid.Parse(MigratedDatabase.SystemAccountId), HttpStatusCode.NotFound, "NOT_FOUND");
        }

        Assert.Equal(
            ["Ada Active Active 1"],
            await _db.QueryAsync(
                $"""
                SELECT concat_ws(' ', c.first_name, c.status, min(a.status), count(a.id)) FROM customers c
                JOIN accounts a ON a.customer_id = c.id WHERE c.id = '{owner.CustomerId}' GROUP BY c.id
                """));

        async Task AssertAsync(string? token, Guid? customerId, Guid accountId, HttpStatusCode status, string code)
        {
            var url = path.Replace("{customer}", $"{customerId}").Replace("{account}", $"{accountId}");
            var response = await _http.SendAsync(
                new HttpMethod(method), $"/api/v1/{url}", token,
                body is null ? null : JsonSerializer.Deserialize<JsonElement>(body));
            await response.AssertProblemAsync(status, code);
        }
    }

    [Theory]
    [InlineData("GET", "customers?page=0", null, "page")]
    [InlineData("GET", "customers?page=501", null, "page")]
    [InlineData("GET", "customers?pageSize=101", null, "pageSize")]
    [InlineData("GET", "customers?sort=name", null, "sort")]
    [InlineData("GET", "customers?status=Closed", null, "status")]
    [InlineData("GET", "customers?status=Active,Rejected", null, "status")]
    [InlineData("GET", "customers?status=1", null, "status")]
    [InlineData("GET", "customers?customerNumber=1", null, "customerNumber")]
    [InlineData("GET", "customers?email=%00", null, "email")]
    [InlineData("GET", "customers?name=%00", null, "name")]
    [InlineData("GET", "customers/1", null, "id")]
    [InlineData("PUT", "customers/{id}", """{"firstName":"Eve","lastName":"Eve"}""", "version")]
    [InlineData("PUT", "customers/{id}", """{"firstName":" ","lastName":"Eve","version":1}""", "firstName")]
    [InlineData("POST", "customers/{id}/reject", "{}", "reason")]
    [InlineData("POST", "customers/{id}/suspend", """{"reason":" "}""", "reason")]
    [InlineData("POST", "customers/{id}/reactivate", """{"reason":"a\u0000b"}""", "reason")]
    [InlineData("POST", "customers/{id}/accounts", """{"currency":"USD"}""", "currency")]
    [InlineData("GET", "customers/{id}/accounts?status=Open", null, "status")]
    [InlineData("GET", "customers/{id}/accounts?status=Active,Passive", null, "status")]
    [InlineData("GET", "customers/{id}/accounts?status=1", null, "status")]
    [InlineData("PATCH", "accounts/{id}/status", """{"status":"Passive"}""", "reason")]
    [InlineData("PATCH", "accounts/{id}/status", """{"reason":"Because"}""", "status")]
    [InlineData("PATCH", "accounts/{id}/status", """{"status":"Closed","reason":"Because"}""", "status")]
    public async Task Invalid_request_is_rejected(string method, string path, string? body, string field)
    {
        var admin = await _db.AddTokenAsync(await _db.AddAdminAsync());

        var response = await _http.SendAsync(
            new HttpMethod(method), $"/api/v1/{path.Replace("{id}", $"{Guid.NewGuid()}")}", admin,
            body is null ? null : JsonSerializer.Deserialize<JsonElement>(body));

        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(field, Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
    }
}
