using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Identity;

namespace PaySync.IntegrationTests;

// The Api runs as paysync_app. The customers are added directly, because approval is not tested here.
public sealed class PinTests(CodeFixture fixture) : IClassFixture<CodeFixture>
{
    private const string Pin = "482915";

    private readonly AuthDatabase _db = fixture.Database;
    private readonly HttpClient _http = fixture.Http;

    [Fact]
    public async Task Customer_sets_a_pin_and_recovers_it_after_a_lock()
    {
        var (customer, token) = await AddCustomerAsync();
        Assert.Equal("NotSet", await ReadPinStatusAsync(token));

        var code = await RequestCodeAsync(customer, token);
        var set = await _http.SetPinAsync(token, code, Pin);

        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        Assert.Equal("no-store", set.Headers.CacheControl?.ToString());
        Assert.Equal("Set", await ReadPinStatusAsync(token));
        Assert.Equal(["0 used"], await fixture.ReadCodesAsync(customer.Id));
        await AssertHashAsync(customer.Id, Pin);
        // A used code does not work again.
        await AssertNotSetAsync(_http.SetPinAsync(token, code, "591827"), "VERIFICATION_CODE_INVALID");
        await AssertHashAsync(customer.Id, Pin);

        // Recovery replaces the PIN, so it also works after its key was lost.
        await _db.ExecuteAsync(
            $"""
            UPDATE pin_credentials SET failed_attempts = 5, locked_at = now(), pin_key_id = 'lost',
                changed_at = now() - interval '1 day'
            WHERE user_id = '{customer.Id}'
            """);
        Assert.Equal("Locked", await ReadPinStatusAsync(token));
        await fixture.AgeCodesAsync(customer.Id, "61 seconds");
        code = await RequestCodeAsync(customer, token);
        Assert.Equal(HttpStatusCode.NoContent, (await _http.SetPinAsync(token, code, "591827")).StatusCode);

        Assert.Equal("Set", await ReadPinStatusAsync(token));
        await AssertHashAsync(customer.Id, "591827");
        Assert.Equal(["true"], await _db.QueryAsync(
            $"""
            SELECT (failed_attempts = 0 AND locked_at IS NULL AND changed_at > now() - interval '1 minute')::text
            FROM pin_credentials WHERE user_id = '{customer.Id}'
            """));
        Assert.Equal(
            ["VerificationCodeIssued", "PinSet", "VerificationCodeIssued", "PinSet"],
            await _db.QueryAsync($"SELECT action FROM audit_logs WHERE actor_user_id = '{customer.Id}' ORDER BY id"));
        var audit = string.Join('\n', await _db.QueryAsync("SELECT details::text FROM audit_logs WHERE details IS NOT NULL"));
        Assert.DoesNotContain("591827", audit + fixture.Api.Output.Replace(customer.Id.ToString("D"), ""));
    }

    [Fact]
    public async Task Pin_needs_both_the_password_and_the_code()
    {
        var (customer, token) = await AddCustomerAsync();
        await AssertNotSetAsync(_http.RequestPinCodeAsync(token, "wrong password"), "PASSWORD_INCORRECT");
        Assert.Empty(await fixture.ReadCodesAsync(customer.Id));
        // Without any code, then with a wrong one.
        await AssertNotSetAsync(_http.SetPinAsync(token, "123456", Pin), "VERIFICATION_CODE_INVALID");
        var code = await RequestCodeAsync(customer, token);
        await AssertNotSetAsync(_http.SetPinAsync(token, CodeFixture.Wrong(code), Pin), "VERIFICATION_CODE_INVALID");
        Assert.Equal(["1 current"], await fixture.ReadCodesAsync(customer.Id));

        // Wrong passwords never reach the code, and the fifth locks the password.
        for (var i = 0; i < 4; i++)
        {
            await AssertNotSetAsync(_http.SetPinAsync(token, code, Pin, "wrong password"), "PASSWORD_INCORRECT");
        }

        await AssertNotSetAsync(_http.SetPinAsync(token, code, Pin, "wrong password"), "PASSWORD_LOCKED");
        await AssertNotSetAsync(_http.SetPinAsync(token, code, Pin), "PASSWORD_LOCKED");
        await AssertNotSetAsync(_http.RequestPinCodeAsync(token), "PASSWORD_LOCKED");
        Assert.Equal(["1 current"], await fixture.ReadCodesAsync(customer.Id));
        Assert.Equal("NotSet", await ReadPinStatusAsync(token));
        Assert.Equal(
            ["PasswordRejected 6", "PasswordRejected LOCKED_OUT 2", "UserLockedOut 1"],
            await _db.QueryAsync(
                $"""
                SELECT concat_ws(' ', action, details->>'result', count(*)) FROM audit_logs
                WHERE actor_user_id = '{customer.Id}' AND entity_id = '{customer.Id}'
                GROUP BY action, details ORDER BY 1
                """));
    }

    [Fact]
    public async Task Fifth_wrong_code_ends_the_code()
    {
        var (customer, token) = await AddCustomerAsync();
        var code = await RequestCodeAsync(customer, token);

        await Task.WhenAll(
            Enumerable.Range(0, 5).Select(_ => _http.SetPinAsync(token, CodeFixture.Wrong(code), Pin)));

        Assert.Equal(["5 invalid"], await fixture.ReadCodesAsync(customer.Id));
        await AssertNotSetAsync(_http.SetPinAsync(token, code, Pin), "VERIFICATION_CODE_INVALID");
    }

    [Fact]
    public async Task Code_is_used_once_by_parallel_requests()
    {
        var (customer, token) = await AddCustomerAsync();
        var code = await RequestCodeAsync(customer, token);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => _http.SetPinAsync(token, code, Pin)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        Assert.Equal(["1"], await _db.QueryAsync(
            $"SELECT count(*) FROM audit_logs WHERE action = 'PinSet' AND actor_user_id = '{customer.Id}'"));
    }

    [Fact]
    public async Task Code_requests_are_limited()
    {
        var (customer, token) = await AddCustomerAsync();
        await RequestCodeAsync(customer, token);

        await AssertLimitedAsync(1, 60);
        for (var i = 0; i < 4; i++)
        {
            await fixture.AgeCodesAsync(customer.Id, "61 seconds");
            await RequestCodeAsync(customer, token);
        }

        // Five codes in the last five minutes: the first one counts for almost an hour.
        await fixture.AgeCodesAsync(customer.Id, "61 seconds");
        await AssertLimitedAsync(50 * 60, 55 * 60);
        Assert.Equal(5, (await fixture.ReadCodesAsync(customer.Id)).Count);

        async Task AssertLimitedAsync(int from, int to)
        {
            var response = await _http.RequestPinCodeAsync(token);
            await response.AssertProblemAsync(HttpStatusCode.TooManyRequests, "RATE_LIMITED");
            Assert.InRange(response.Headers.RetryAfter!.Delta!.Value.TotalSeconds, from, to);
        }
    }

    [Fact]
    public async Task Code_requests_are_limited_to_ten_in_24_hours()
    {
        var (customer, token) = await AddCustomerAsync();
        var code = await RequestCodeAsync(customer, token);
        await fixture.AgeCodesAsync(customer.Id, "2 minutes");
        // Nine expired codes, used or invalidated, from 14 to 22 hours ago.
        await _db.ExecuteAsync(
            $"""
            INSERT INTO verification_codes
                (id, user_id, purpose, code_hash, code_key_id, created_at, expires_at, consumed_at, invalidated_at)
            SELECT gen_random_uuid(), '{customer.Id}', 'PinSetup', decode(repeat('00', 32), 'hex'), 'k1',
                t, t + interval '10 minutes', CASE WHEN h % 2 = 0 THEN t END, CASE WHEN h % 2 = 1 THEN t END
            FROM generate_series(14, 22) h, LATERAL (SELECT now() - make_interval(hours => h) AS t) times
            """);
        var before = await fixture.ReadCodesAsync(customer.Id);
        Assert.Equal(10, before.Count);

        var response = await _http.RequestPinCodeAsync(token);

        await response.AssertProblemAsync(HttpStatusCode.TooManyRequests, "RATE_LIMITED");
        // The oldest code leaves the window in two hours.
        Assert.InRange(response.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 115 * 60, 120 * 60);
        Assert.Equal(before, await fixture.ReadCodesAsync(customer.Id));
        Assert.Equal(HttpStatusCode.NoContent, (await _http.SetPinAsync(token, code, Pin)).StatusCode);

        await fixture.AgeCodesAsync(customer.Id, "2 hours");
        await RequestCodeAsync(customer, token);
        Assert.Equal(11, (await fixture.ReadCodesAsync(customer.Id)).Count);
    }

    [Fact]
    public async Task Code_with_an_unknown_key_is_neither_used_nor_counted()
    {
        var (customer, token) = await AddCustomerAsync();
        var code = await RequestCodeAsync(customer, token);
        await _db.ExecuteAsync($"UPDATE verification_codes SET code_key_id = 'lost' WHERE user_id = '{customer.Id}'");

        await (await _http.SetPinAsync(token, code, Pin))
            .AssertProblemAsync(HttpStatusCode.ServiceUnavailable, "TEMPORARILY_UNAVAILABLE");

        Assert.Equal(["0 current"], await fixture.ReadCodesAsync(customer.Id));
        Assert.Equal("NotSet", await ReadPinStatusAsync(token));
    }

    [Fact]
    public async Task Customer_has_to_be_active_until_the_pin_is_set()
    {
        var (customer, token) = await AddCustomerAsync();
        var code = await RequestCodeAsync(customer, token);
        var suspend = $"UPDATE customers SET status = 'Suspended' WHERE id = '{customer.CustomerId}'";

        Task<HttpResponseMessage> request;
        await using (var blocker = await _db.OpenAsync())
        {
            await blocker.ExecuteAsync(suspend);
            request = _http.SetPinAsync(token, code, Pin);
            await blocker.WaitForBlockedAsync();
            await blocker.ExecuteAsync("COMMIT");
        }

        await AssertNotSetAsync(request, "CUSTOMER_NOT_ACTIVE");
        await AssertNotSetAsync(_http.RequestPinCodeAsync(token), "CUSTOMER_NOT_ACTIVE");
        Assert.Equal(["0 current"], await fixture.ReadCodesAsync(customer.Id));
        Assert.Equal("NotSet", await ReadPinStatusAsync(token));
    }

    [Fact]
    public async Task Pin_that_is_easy_to_guess_does_not_use_the_code()
    {
        var (customer, token) = await AddCustomerAsync();
        var code = await RequestCodeAsync(customer, token);

        var problem = await (await _http.SetPinAsync(token, code, "123456"))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        Assert.Equal("pin", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
        Assert.Equal(["0 current"], await fixture.ReadCodesAsync(customer.Id));
    }

    [Fact]
    public async Task Admin_has_a_profile_but_no_pin()
    {
        var admin = await _db.AddAdminAsync();
        var token = await _db.AddTokenAsync(admin);

        var profile = await (await _http.SendAsync(HttpMethod.Get, "/api/v1/me", token)).ReadJsonAsync();
        Assert.Equal(
            $$"""{"userId":"{{admin.Id}}","email":"{{admin.Email}}","role":"Admin"}""", profile.GetRawText());
        await (await _http.RequestPinCodeAsync(token)).AssertProblemAsync(HttpStatusCode.Forbidden, "FORBIDDEN");
        await (await _http.SetPinAsync(token, "123456", Pin)).AssertProblemAsync(HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    private async Task<(User Customer, string Token)> AddCustomerAsync()
    {
        var customer = await _db.AddCustomerAsync(CustomerStatus.Active);
        return (customer, await _db.AddTokenAsync(customer));
    }

    private async Task<string> RequestCodeAsync(User customer, string token)
    {
        var response = await _http.RequestPinCodeAsync(token);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var email = await fixture.Emails.TakeAsync(customer.Email!);
        Assert.Equal([$"<{customer.Email}>"], email.Recipients);
        Assert.Contains("Someone else may know your PaySync password.", email.Data);
        return email.Code;
    }

    private async Task<string?> ReadPinStatusAsync(string token) =>
        (await (await _http.SendAsync(HttpMethod.Get, "/api/v1/me", token)).ReadJsonAsync())
            .GetProperty("pinStatus").GetString();

    private static async Task AssertNotSetAsync(Task<HttpResponseMessage> request, string code) =>
        await (await request).AssertProblemAsync(HttpStatusCode.UnprocessableEntity, code);

    // PBKDF2-HMAC-SHA512 with 220,000 iterations over the Base64 of the HMAC, computed without Identity.
    private async Task AssertHashAsync(Guid userId, string pin)
    {
        var row = await _db.QueryAsync(
            $"SELECT pin_key_id || ' ' || pin_hash FROM pin_credentials WHERE user_id = '{userId}'");
        var parts = row.Single().Split(' ');
        Assert.Equal("k1", parts[0]);
        var hash = Convert.FromBase64String(parts[1]);
        Assert.Equal(220_000u, BinaryPrimitives.ReadUInt32BigEndian(hash.AsSpan(5)));
        var mac = Convert.ToBase64String(TestKeys.ComputeMac(TestKeys.Pin, "pin-v1", "k1", $"{userId}", pin));
        Assert.Equal(
            Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(mac), hash.AsSpan(13, 16), 220_000, HashAlgorithmName.SHA512, 32),
            hash[29..]);
    }
}
