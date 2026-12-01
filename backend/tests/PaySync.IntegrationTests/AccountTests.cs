using System.Net;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Identity;

namespace PaySync.IntegrationTests;

// Who may call these endpoints is in AccessTests.
[Collection(CustomerTestGroup.Name)]
public sealed class AccountTests(CodeFixture fixture) : IAsyncLifetime
{
    private readonly AuthDatabase _db = fixture.Database;
    private readonly HttpClient _http = fixture.Http;

    private User _admin = null!;
    private string _adminToken = null!;
    private User _customer = null!;
    private string _token = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _admin = await _db.AddAdminAsync();
        _adminToken = await _db.AddTokenAsync(_admin);
        _customer = await _db.AddCustomerAsync(CustomerStatus.Active);
        _token = await _db.AddTokenAsync(_customer);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Customer_and_admin_open_list_and_read_accounts()
    {
        var first = await OpenAsync(_token);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var account = await first.ReadJsonAsync();
        var firstId = account.GetProperty("id").GetGuid();
        Assert.Matches("^[1-9][0-9]{11}$", account.GetProperty("accountNumber").GetString());
        Assert.Equal("TRY", account.GetProperty("currency").GetString());
        Assert.Equal("0.00", account.GetProperty("balance").GetString());
        Assert.Equal("Active", account.GetProperty("status").GetString());
        Assert.False(account.TryGetProperty("closedAt", out _));
        var secondId = (await (await OpenAsync(_adminToken)).ReadJsonAsync()).GetProperty("id").GetGuid();

        await _db.ExecuteAsync(
            $"""
            UPDATE accounts SET balance = 1234.5 WHERE id = '{firstId}';
            UPDATE accounts SET status = 'Closed', closed_at = now() WHERE id = '{secondId}'
            """);
        foreach (var token in new[] { _token, _adminToken })
        {
            account = await (await _http.SendAsync(HttpMethod.Get, $"/api/v1/accounts/{firstId}", token)).ReadJsonAsync();
            Assert.Equal("1234.50", account.GetProperty("balance").GetString());
            Assert.Equal([firstId, secondId], await ListAsync(token, ""));
            Assert.Equal([secondId], await ListAsync(token, "?status=Closed"));
        }

        account = await (await _http.SendAsync(HttpMethod.Get, $"/api/v1/accounts/{secondId}", _token)).ReadJsonAsync();
        Assert.True(account.TryGetProperty("closedAt", out _));
        Assert.Equal(
            [$"{_customer.Id} {firstId}", $"{_admin.Id} {secondId}"],
            await _db.QueryAsync(
                $"""
                SELECT concat_ws(' ', actor_user_id, entity_id) FROM audit_logs
                WHERE action = 'AccountOpened' AND entity_id IN ('{firstId}', '{secondId}') ORDER BY id
                """));
    }

    [Fact]
    public async Task Parallel_requests_do_not_open_too_many_accounts()
    {
        var responses = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(i => OpenAsync(i % 2 == 0 ? _token : _adminToken)));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        foreach (var response in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            await response.AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "ACCOUNT_LIMIT_REACHED");
        }

        Assert.Equal(["5"], await CountAsync());

        // A passive account still counts, a closed one does not.
        await SetOneAsync("status = 'Passive'");
        await (await OpenAsync(_token)).AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "ACCOUNT_LIMIT_REACHED");
        await SetOneAsync("status = 'Closed', closed_at = now()");
        Assert.Equal(HttpStatusCode.Created, (await OpenAsync(_token)).StatusCode);

        Task SetOneAsync(string change) => _db.ExecuteAsync(
            $"""
            UPDATE accounts SET {change}
            WHERE id = (SELECT id FROM accounts WHERE customer_id = '{_customer.CustomerId}' ORDER BY id LIMIT 1)
            """);
    }

    [Fact]
    public async Task Account_is_not_opened_when_the_suspension_comes_first()
    {
        Task<HttpResponseMessage> open;
        await using (var blocker = await _db.OpenAsync())
        {
            await blocker.ExecuteAsync(
                $"UPDATE customers SET status = 'Suspended' WHERE id = '{_customer.CustomerId}'");
            open = OpenAsync(_token);
            await blocker.WaitForBlockedAsync();
            await blocker.ExecuteAsync("COMMIT");
        }

        await (await open).AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "CUSTOMER_NOT_ACTIVE");
        Assert.Equal(["0"], await CountAsync());
    }

    [Fact]
    public async Task Suspension_waits_for_an_account_that_is_being_opened()
    {
        Task<HttpResponseMessage> open;
        Task<HttpResponseMessage> suspend;
        await using (var blocker = await _db.OpenAsync())
        {
            // Blocks the insert, so the customer is already locked by then.
            await blocker.ExecuteAsync("LOCK TABLE accounts IN SHARE MODE");
            open = OpenAsync(_token);
            await blocker.WaitForBlockedAsync();
            suspend = _http.SendAsync(
                HttpMethod.Post, $"/api/v1/customers/{_customer.CustomerId}/suspend", _adminToken,
                new { reason = "Because" });
            var deadline = DateTime.UtcNow.AddSeconds(10);
            // Other databases have waiting sessions too, and a wait for a row has no database itself.
            while (await blocker.QueryAsync(
                """
                SELECT count(DISTINCT pid) FROM pg_locks WHERE NOT granted AND pid IN (
                    SELECT l.pid FROM pg_locks l JOIN pg_database d ON d.oid = l.database
                    WHERE d.datname = current_database())
                """) is not ["2"])
            {
                Assert.True(DateTime.UtcNow < deadline, "The suspension did not wait for the customer.");
                await Task.Delay(50, Ct);
            }

            await blocker.ExecuteAsync("COMMIT");
        }

        Assert.Equal(HttpStatusCode.Created, (await open).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await suspend).StatusCode);
        Assert.Equal(["1"], await CountAsync());
        Assert.Equal(["Suspended"], await _db.QueryAsync(
            $"SELECT status FROM customers WHERE id = '{_customer.CustomerId}'"));
    }

    [Fact]
    public async Task Admin_switches_an_account_between_active_and_passive()
    {
        var id = await _db.AddAccountAsync(_customer);
        // It may still hold money.
        await _db.ExecuteAsync($"UPDATE accounts SET balance = 10 WHERE id = '{id}'");

        await AssertRejectedAsync("Active");
        // Only one of them finds an active account.
        var responses = await Task.WhenAll(ChangeAsync("Passive"), ChangeAsync("Passive"));
        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        var account = await responses.Single(r => r.StatusCode == HttpStatusCode.OK).ReadJsonAsync();
        Assert.Equal("Passive", account.GetProperty("status").GetString());
        Assert.Equal("10.00", account.GetProperty("balance").GetString());
        Assert.Equal(HttpStatusCode.OK, (await ChangeAsync("Active")).StatusCode);

        await _db.ExecuteAsync(
            $"UPDATE accounts SET balance = 0, status = 'Closed', closed_at = now() WHERE id = '{id}'");
        await AssertRejectedAsync("Active");
        await AssertRejectedAsync("Passive");
        Assert.Equal(
            [$"{_admin.Id} Active Passive Because", $"{_admin.Id} Passive Active Because"],
            await _db.QueryAsync(
                $"""
                SELECT concat_ws(' ', actor_user_id, details->>'from', details->>'to', details->>'reason')
                FROM audit_logs WHERE action = 'AccountStatusChanged' AND entity_id = '{id}' ORDER BY id
                """));

        Task<HttpResponseMessage> ChangeAsync(string status) => _http.SendAsync(
            HttpMethod.Patch, $"/api/v1/accounts/{id}/status", _adminToken, new { status, reason = "Because" });

        async Task AssertRejectedAsync(string status) =>
            await (await ChangeAsync(status)).AssertProblemAsync(HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
    }

    private Task<HttpResponseMessage> OpenAsync(string token) => _http.SendAsync(
        HttpMethod.Post, $"/api/v1/customers/{_customer.CustomerId}/accounts", token, new { currency = "TRY" });

    private async Task<List<Guid>> ListAsync(string token, string query)
    {
        var response = await _http.SendAsync(
            HttpMethod.Get, $"/api/v1/customers/{_customer.CustomerId}/accounts{query}", token);
        return [.. (await response.ReadJsonAsync()).EnumerateArray().Select(a => a.GetProperty("id").GetGuid())];
    }

    private Task<List<string>> CountAsync() =>
        _db.QueryAsync($"SELECT count(*) FROM accounts WHERE customer_id = '{_customer.CustomerId}'");
}
