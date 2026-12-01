using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Npgsql;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Identity;

namespace PaySync.IntegrationTests;

[Collection(CustomerTestGroup.Name)]
public sealed class TransactionLimitTests(CodeFixture fixture) : IAsyncLifetime
{
    private const string Path = "/api/v1/me/transaction-limit";
    private const string Pin = "482915";
    private const string WrongPin = "591827";

    private readonly AuthDatabase _db = fixture.Database;
    private readonly HttpClient _http = fixture.Http;

    private User _customer = null!;
    private string _token = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Every test has a customer with a PIN and two wrong attempts.
    public async ValueTask InitializeAsync()
    {
        _customer = await _db.AddCustomerAsync(CustomerStatus.Active);
        _token = await _db.AddTokenAsync(_customer);
        await _db.SetPinAsync(_customer, Pin);
        await _db.ExecuteAsync($"UPDATE pin_credentials SET failed_attempts = 2 WHERE user_id = '{_customer.Id}'");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Right_pin_changes_the_limit_and_resets_the_count()
    {
        await AssertProfileAsync(_http, "null", "50000.00", "50000.00");

        var response = await SetAsync(_http, "1250.5", Pin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            """{"transactionLimit":"1250.50","systemMaxTransactionLimit":"50000.00","effectiveTransactionLimit":"1250.50"}""",
            (await response.ReadJsonAsync()).GetRawText());
        Assert.Equal(["1250.50 0 open"], await ReadStateAsync());
        await AssertProfileAsync(_http, "1250.50", "50000.00", "1250.50");

        // Raising it also needs the PIN. The system limit itself is allowed.
        await AssertErrorAsync(SetAsync(_http, "50000", WrongPin), "PIN_INCORRECT");
        Assert.Equal(["1250.50 1 open"], await ReadStateAsync());
        Assert.Equal(HttpStatusCode.OK, (await SetAsync(_http, "50000", Pin)).StatusCode);
        Assert.Equal(["50000.00 0 open"], await ReadStateAsync());

        Assert.Equal(["true"], await _db.QueryAsync(
            $"SELECT (updated_at > created_at)::text FROM customers WHERE id = '{_customer.CustomerId}'"));
        Assert.Equal(
            [
                """TransactionLimitChanged Customer {"to": 1250.5, "from": null}""",
                """PinRejected User {"failedAttempts": 1}""",
                """TransactionLimitChanged Customer {"to": 50000, "from": 1250.50}""",
            ],
            await ReadAuditAsync());
        var output = fixture.Api.Output;
        Assert.DoesNotContain(Pin, output.Replace($"{_customer.Id}", ""));
        Assert.DoesNotContain(WrongPin, output.Replace($"{_customer.Id}", ""));
    }

    [Fact]
    public async Task Lower_system_limit_applies_but_keeps_the_personal_one()
    {
        await _db.ExecuteAsync($"UPDATE customers SET transaction_limit = 900 WHERE id = '{_customer.CustomerId}'");
        using var api = await ApiClient.StartAsync(
            _db.AppConnection,
            settings: [("Limits__SystemMaxTransactionLimit", "100.5"), ("RateLimits__PerUserPerMinute", "1")]);
        using var http = new HttpClient { BaseAddress = api.BaseAddress };

        await AssertProfileAsync(http, "900.00", "100.50", "100.50");
        await (await SetAsync(http, "100.51", Pin)).AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await (await SetAsync(http, "100", Pin)).AssertProblemAsync(HttpStatusCode.TooManyRequests, "RATE_LIMITED");
        Assert.Equal(["900.00 2 open"], await ReadStateAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("0.00")]
    [InlineData("-1")]
    [InlineData("10.001")]
    [InlineData("50000.01")]
    [InlineData("100000000000000000")]
    [InlineData("1e3")]
    [InlineData("1,5")]
    [InlineData(5)]
    public async Task Invalid_amount_changes_nothing_and_costs_no_attempt(object amount)
    {
        var problem = await (await SetAsync(_http, amount, WrongPin))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        Assert.Contains(problem.GetProperty("errors").EnumerateObject(), e => e.Name.EndsWith("amount", StringComparison.Ordinal));
        Assert.Equal(["none 2 open"], await ReadStateAsync());
    }

    [Fact]
    public async Task Admin_has_no_limit()
    {
        var admin = await _db.AddTokenAsync(await _db.AddAdminAsync());

        await (await _http.SendAsync(HttpMethod.Put, Path, admin, new { amount = "10", pin = Pin }))
            .AssertProblemAsync(HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    [Fact]
    public async Task Parallel_wrong_pins_are_all_counted_and_the_fifth_locks_the_pin()
    {
        await _db.ExecuteAsync($"UPDATE pin_credentials SET failed_attempts = 0 WHERE user_id = '{_customer.Id}'");

        var responses = await Task.WhenAll(Enumerable.Range(0, 7).Select(_ => SetAsync(_http, "10", WrongPin)));

        List<int> remaining = [];
        var locked = 0;
        foreach (var response in responses)
        {
            var isLocked = (await response.Content.ReadAsStringAsync(Ct)).Contains("PIN_LOCKED", StringComparison.Ordinal);
            var problem = await response.AssertProblemAsync(
                HttpStatusCode.UnprocessableEntity, isLocked ? "PIN_LOCKED" : "PIN_INCORRECT");
            Assert.Equal(!isLocked, problem.TryGetProperty("remainingAttempts", out var attempts));
            if (isLocked)
            {
                locked++;
            }
            else
            {
                remaining.Add(attempts.GetInt32());
            }
        }

        Assert.Equal([1, 2, 3, 4], remaining.Order());
        Assert.Equal(3, locked);
        await AssertErrorAsync(SetAsync(_http, "10", Pin), "PIN_LOCKED");
        Assert.Equal(["none 5 locked"], await ReadStateAsync());
        Assert.Equal(
            [
                .. Enumerable.Range(1, 5).Select(i => $$"""PinRejected User {"failedAttempts": {{i}}}"""),
                "PinLocked User",
            ],
            await ReadAuditAsync());
    }

    [Fact]
    public async Task Pin_has_to_be_set()
    {
        var customer = await _db.AddCustomerAsync(CustomerStatus.Active);

        var response = await _http.SendAsync(
            HttpMethod.Put, Path, await _db.AddTokenAsync(customer), new { amount = "10", pin = Pin });

        await response.AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "PIN_NOT_SET");
    }

    [Theory]
    [InlineData(Pin)]
    [InlineData(WrongPin)]
    public async Task Pin_with_an_unknown_key_is_not_counted(string pin)
    {
        // The hash cannot even be read, so this fails with a 500 if the hash is checked first.
        await _db.ExecuteAsync(
            $"UPDATE pin_credentials SET pin_key_id = 'lost', pin_hash = '!' WHERE user_id = '{_customer.Id}'");

        await (await SetAsync(_http, "10", pin))
            .AssertProblemAsync(HttpStatusCode.ServiceUnavailable, "TEMPORARILY_UNAVAILABLE");

        Assert.Equal(["none 2 open"], await ReadStateAsync());
        Assert.Empty(await ReadAuditAsync());
        await fixture.Api.WaitForLogAsync("The PIN key lost is not configured.");
    }

    [Fact]
    public async Task Customer_who_is_suspended_meanwhile_keeps_the_limit()
    {
        Task<HttpResponseMessage> request;
        await using (var blocker = await _db.OpenAsync())
        {
            await blocker.ExecuteAsync(
                $"UPDATE customers SET status = 'Suspended' WHERE id = '{_customer.CustomerId}'");
            request = SetAsync(_http, "10", Pin);
            await blocker.WaitForBlockedAsync();
            await blocker.ExecuteAsync("COMMIT");
        }

        await AssertErrorAsync(request, "CUSTOMER_NOT_ACTIVE");
        // The PIN was right, so the count is reset all the same.
        Assert.Equal(["none 0 open"], await ReadStateAsync());
        Assert.Empty(await ReadAuditAsync());
    }

    [Fact]
    public async Task Nothing_changes_when_the_audit_record_cannot_be_written()
    {
        await _db.ExecuteAsync("REVOKE INSERT ON audit_logs FROM paysync_app");
        try
        {
            foreach (var pin in new[] { Pin, WrongPin })
            {
                await (await SetAsync(_http, "10", pin))
                    .AssertProblemAsync(HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
            }
        }
        finally
        {
            await _db.ExecuteAsync("GRANT INSERT ON audit_logs TO paysync_app");
        }

        Assert.Equal(["none 2 open"], await ReadStateAsync());
    }

    [Theory]
    [InlineData(WrongPin, "none 3 open", "PinRejected User {\"failedAttempts\": 3}")]
    [InlineData(Pin, "10.00 0 open", "TransactionLimitChanged Customer {\"to\": 10, \"from\": null}")]
    public async Task Request_is_completed_although_the_client_disconnects(string pin, string state, string audit)
    {
        using var disconnect = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using (var blocker = await _db.OpenAsync())
        {
            await blocker.ExecuteAsync(
                $"UPDATE pin_credentials SET failed_attempts = 2 WHERE user_id = '{_customer.Id}'");
            using var message = new HttpRequestMessage(HttpMethod.Put, Path);
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            message.Content = JsonContent.Create(new { amount = "10", pin });
            var request = _http.SendAsync(message, disconnect.Token);
            await blocker.WaitForBlockedAsync();
            // Closes the socket. The wait gives the Api time to notice and to cancel its work.
            await disconnect.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
            await Task.Delay(TimeSpan.FromSeconds(1), Ct);
            await blocker.ExecuteAsync("COMMIT");
        }

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while ((await ReadStateAsync()).Single() != state)
        {
            Assert.True(DateTime.UtcNow < deadline, "The request was not completed.");
            await Task.Delay(50, Ct);
        }

        Assert.Equal([audit], await ReadAuditAsync());
    }

    [Theory]
    [InlineData(WrongPin, "none 3 open", "PinRejected User {\"failedAttempts\": 3}")]
    [InlineData(Pin, "10.00 0 open", "TransactionLimitChanged Customer {\"to\": 10, \"from\": null}")]
    public async Task Lost_answer_to_the_commit_is_a_503_without_a_retry(string pin, string state, string audit)
    {
        var connection = new NpgsqlConnectionStringBuilder(_db.AppConnection);
        using var proxy = new FreezableProxy(connection.Host!, connection.Port) { LosesCommitAnswers = true };
        (connection.Host, connection.Port) = ("127.0.0.1", proxy.Port);
        using var api = await ApiClient.StartAsync(connection.ConnectionString);
        using var http = new HttpClient { BaseAddress = api.BaseAddress };

        await (await SetAsync(http, "10", pin))
            .AssertProblemAsync(HttpStatusCode.ServiceUnavailable, "TEMPORARILY_UNAVAILABLE");

        // The database did commit, and only once.
        Assert.Equal([state], await ReadStateAsync());
        Assert.Equal([audit], await ReadAuditAsync());
    }

    private Task<HttpResponseMessage> SetAsync(HttpClient http, object amount, string pin) =>
        http.SendAsync(HttpMethod.Put, Path, _token, new { amount, pin });

    private static async Task AssertErrorAsync(Task<HttpResponseMessage> request, string code) =>
        await (await request).AssertProblemAsync(HttpStatusCode.UnprocessableEntity, code);

    private async Task AssertProfileAsync(HttpClient http, string personal, string systemMax, string effective)
    {
        var profile = await (await http.SendAsync(HttpMethod.Get, "/api/v1/me", _token)).ReadJsonAsync();
        // Null is sent too.
        Assert.Equal(personal, profile.GetProperty("transactionLimit").GetString() ?? "null");
        Assert.Equal(systemMax, profile.GetProperty("systemMaxTransactionLimit").GetString());
        Assert.Equal(effective, profile.GetProperty("effectiveTransactionLimit").GetString());
    }

    /// <summary>The personal limit, the wrong attempts and whether the PIN is locked.</summary>
    private Task<List<string>> ReadStateAsync() => _db.QueryAsync(
        $"""
        SELECT concat_ws(' ', coalesce(c.transaction_limit::text, 'none'), p.failed_attempts,
            CASE WHEN p.locked_at IS NULL THEN 'open' ELSE 'locked' END)
        FROM users u JOIN customers c ON c.id = u.customer_id JOIN pin_credentials p ON p.user_id = u.id
        WHERE u.id = '{_customer.Id}'
        """);

    private Task<List<string>> ReadAuditAsync() => _db.QueryAsync(
        $"""
        SELECT concat_ws(' ', action, entity_type, details) FROM audit_logs
        WHERE actor_user_id = '{_customer.Id}' AND entity_id IN ('{_customer.Id}', '{_customer.CustomerId}')
        ORDER BY occurred_at, action DESC
        """);
}
