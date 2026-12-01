using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Email;
using PaySync.Infrastructure.Identity;

namespace PaySync.IntegrationTests;

// Registration, the emailed code and what both mean for login. The Api runs as paysync_app.
public sealed class RegistrationTests(CodeFixture fixture) : IClassFixture<CodeFixture>
{
    private readonly AuthDatabase _db = fixture.Database;
    private readonly HttpClient _http = fixture.Http;
    private readonly SmtpCatcher _emails = fixture.Emails;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Customer_registers_verifies_the_email_and_signs_in_once_approved()
    {
        var email = NewEmail();
        var registered = await _http.RegisterAsync(email);

        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        Assert.Equal("no-store", registered.Headers.CacheControl?.ToString());
        var body = await registered.ReadJsonAsync();
        Assert.Equal(
            ["customerId", "customerNumber", "status"],
            body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("PendingApproval", body.GetProperty("status").GetString());
        Assert.Matches("^[1-9][0-9]{9}$", body.GetProperty("customerNumber").GetString());
        var customerId = body.GetProperty("customerId").GetGuid();
        var user = await FindUserAsync(email);
        Assert.Equal(
            ["Customer PendingApproval unverified no-pin"],
            await _db.QueryAsync(
                $"""
                SELECT concat_ws(' ', u.role, c.status, CASE WHEN NOT u.email_confirmed THEN 'unverified' END,
                    CASE WHEN p.pin_hash IS NULL THEN 'no-pin' END)
                FROM users u JOIN customers c ON c.id = u.customer_id JOIN pin_credentials p ON p.user_id = u.id
                WHERE u.id = '{user}' AND c.id = '{customerId}'
                """));

        // The registered address only, and the code only in the body of the email.
        var message = await _emails.TakeAsync(email);
        Assert.Equal([$"<{email}>"], message.Recipients);
        Assert.Contains("\nSubject: PaySync: verify your email address", "\n" + message.Headers);
        Assert.DoesNotContain(message.Code, message.Headers.Split('\n').Single(h => h.StartsWith("Subject:", StringComparison.Ordinal)));
        await AssertHashAsync(user, "EmailVerification", message.Code);

        // The missing verification comes before the status, and neither shows without the password.
        await SetStatusAsync(customerId, CustomerStatus.Rejected);
        await AssertLoginAsync(email, HttpStatusCode.Forbidden, "EMAIL_NOT_VERIFIED");
        await (await _http.LoginAsync(email, "wrong password"))
            .AssertProblemAsync(HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");

        Assert.Equal(
            HttpStatusCode.NoContent, (await _http.VerifyEmailAsync(email.ToUpperInvariant(), message.Code)).StatusCode);
        Assert.Equal(["0 used"], await fixture.ReadCodesAsync(user));
        Assert.Equal(["true"], await _db.QueryAsync($"SELECT email_confirmed::text FROM users WHERE id = '{user}'"));

        await AssertLoginAsync(email, HttpStatusCode.Forbidden, "CUSTOMER_REJECTED");
        await (await _http.LoginAsync(email, "wrong password"))
            .AssertProblemAsync(HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
        await SetStatusAsync(customerId, CustomerStatus.PendingApproval);
        await AssertLoginAsync(email, HttpStatusCode.Forbidden, "CUSTOMER_PENDING_APPROVAL");
        Assert.Equal(["0"], await _db.QueryAsync($"SELECT count(*) FROM sessions WHERE user_id = '{user}'"));
        await SetStatusAsync(customerId, CustomerStatus.Suspended);
        Assert.Equal(HttpStatusCode.OK, (await _http.LoginAsync(email, AuthDatabase.Password)).StatusCode);
        await SetStatusAsync(customerId, CustomerStatus.Active);
        Assert.Equal(HttpStatusCode.OK, (await _http.LoginAsync(email, AuthDatabase.Password)).StatusCode);

        Assert.Equal(
            [
                "CustomerRegistered", "VerificationCodeIssued EmailVerification", "LoginFailed EMAIL_NOT_VERIFIED",
                "LoginFailed", "EmailVerified", "LoginFailed CUSTOMER_REJECTED", "LoginFailed",
                "LoginFailed CUSTOMER_PENDING_APPROVAL", "LoginSucceeded", "LoginSucceeded",
            ],
            await _db.QueryAsync(
                $"""
                SELECT concat_ws(' ', action, details->>'purpose', details->>'result') FROM audit_logs
                WHERE actor_user_id = '{user}' OR entity_id IN ('{user}', '{customerId}')
                    OR entity_id IN (SELECT id FROM verification_codes WHERE user_id = '{user}')
                ORDER BY id
                """));
    }

    [Theory]
    [InlineData("email", "a@example.test\r\nBcc: b@example.test")]
    [InlineData("email", "a@example.test\nBcc: b@example.test")]
    [InlineData("email", "a@example.test,b@example.test")]
    [InlineData("email", "<a@example.test> b@example.test")]
    [InlineData("email", "\u00E7@example.test")]
    [InlineData("email", "a@localhost")]
    [InlineData("password", "only eleven")]
    [InlineData("password", "abababababababab")]
    [InlineData("firstName", " ")]
    [InlineData("lastName", "a\u0000b")]
    [InlineData("phone", "")]
    [InlineData("phone", "05551112233")]
    public async Task Invalid_registration_is_rejected(string field, string value)
    {
        var request = new Dictionary<string, string>
        {
            ["email"] = NewEmail(),
            ["password"] = AuthDatabase.Password,
            ["firstName"] = "Ada",
            ["lastName"] = "Yilmaz",
            ["phone"] = "+905551112233",
            [field] = value,
        };

        var response = await _http.PostAsJsonAsync("/api/v1/customers", request, Ct);

        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(field, Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
    }

    [Fact]
    public async Task Parallel_registrations_create_one_customer_per_email()
    {
        var email = NewEmail();

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(i => _http.RegisterAsync(i % 2 == 0 ? email : email.ToUpperInvariant())));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        foreach (var response in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            await response.AssertProblemAsync(HttpStatusCode.Conflict, "EMAIL_ALREADY_REGISTERED");
        }

        Assert.Equal(["0"], await _db.QueryAsync(
            "SELECT count(*) FROM customers WHERE id NOT IN (SELECT customer_id FROM users WHERE customer_id IS NOT NULL)"));
    }

    [Fact]
    public async Task Every_problem_with_a_code_gets_the_same_answer()
    {
        var (email, user, code) = await RegisterAsync();
        var answers = new List<string>
        {
            await VerifyAsync("nobody@example.test", code),
            await VerifyAsync(email, CodeFixture.Wrong(code)),
        };
        Assert.Equal(["1 current"], await fixture.ReadCodesAsync(user));

        await fixture.AgeCodesAsync(user, "10 minutes");
        answers.Add(await VerifyAsync(email, code));
        // An expired code is not an attempt.
        Assert.Equal(["1 current"], await fixture.ReadCodesAsync(user));

        await _http.ResendEmailCodeAsync(email);
        var newCode = (await _emails.TakeAsync(email)).Code;
        Assert.Equal(["1 invalid", "0 current"], await fixture.ReadCodesAsync(user));
        // The replaced code could be the same as the new one by chance.
        if (newCode != code)
        {
            answers.Add(await VerifyAsync(email, code));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await _http.VerifyEmailAsync(email, newCode)).StatusCode);
        answers.Add(await VerifyAsync(email, newCode));

        Assert.Single(answers.Distinct());

        async Task<string> VerifyAsync(string address, string value)
        {
            var problem = await (await _http.VerifyEmailAsync(address, value))
                .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "VERIFICATION_CODE_INVALID");
            return string.Join('\n', problem.EnumerateObject().Where(p => p.Name != "traceId"));
        }
    }

    [Fact]
    public async Task Parallel_wrong_codes_are_all_counted_and_the_fifth_ends_the_code()
    {
        var (email, user, code) = await RegisterAsync();

        await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => _http.VerifyEmailAsync(email, CodeFixture.Wrong(code))));
        Assert.Equal(["4 current"], await fixture.ReadCodesAsync(user));
        await _http.VerifyEmailAsync(email, CodeFixture.Wrong(code));
        Assert.Equal(["5 invalid"], await fixture.ReadCodesAsync(user));

        await (await _http.VerifyEmailAsync(email, code))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "VERIFICATION_CODE_INVALID");
        Assert.Equal(["1,2,3,4,5"], await _db.QueryAsync(
            $"""
            SELECT string_agg(details->>'failedAttempts', ',' ORDER BY id) FROM audit_logs
            WHERE action = 'VerificationCodeRejected'
                AND entity_id IN (SELECT id FROM verification_codes WHERE user_id = '{user}')
            """));
    }

    [Fact]
    public async Task Code_is_used_once_by_parallel_requests()
    {
        var (email, user, code) = await RegisterAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => _http.VerifyEmailAsync(email, code)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        Assert.Equal(["0 used"], await fixture.ReadCodesAsync(user));
    }

    [Fact]
    public async Task Resend_gives_one_answer_and_keeps_the_limits()
    {
        var (email, user, _) = await RegisterAsync();

        // Too soon.
        await ResendAsync(email);
        Assert.Equal(["0 current"], await fixture.ReadCodesAsync(user));

        // Requests that wait for each other must not each send a code.
        for (var sent = 2; sent <= 5; sent++)
        {
            await fixture.AgeCodesAsync(user, "61 seconds");
            await Task.WhenAll(ResendAsync(email), ResendAsync(email), ResendAsync(email));
            Assert.Equal(sent, (await fixture.ReadCodesAsync(user)).Count);
        }

        // The fifth code of the hour was the last one, until the first is an hour old.
        await fixture.AgeCodesAsync(user, "55 minutes");
        await ResendAsync(email);
        Assert.Equal(5, (await fixture.ReadCodesAsync(user)).Count);
        await fixture.AgeCodesAsync(user, "1 minute");
        await ResendAsync(email);
        Assert.Equal(
            ["0 invalid", "0 invalid", "0 invalid", "0 invalid", "0 invalid", "0 current"],
            await fixture.ReadCodesAsync(user));

        // Nothing to send.
        var verified = await _db.AddCustomerAsync(CustomerStatus.Active);
        await ResendAsync(verified.Email!);
        Assert.Empty(await fixture.ReadCodesAsync(verified.Id));
        await ResendAsync("nobody@example.test");

        async Task ResendAsync(string address)
        {
            var response = await _http.ResendEmailCodeAsync(address);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        }
    }

    [Fact]
    public async Task Code_with_an_unknown_key_is_neither_used_nor_counted()
    {
        var (email, user, code) = await RegisterAsync();
        await _db.ExecuteAsync($"UPDATE verification_codes SET code_key_id = 'lost' WHERE user_id = '{user}'");

        await (await _http.VerifyEmailAsync(email, code))
            .AssertProblemAsync(HttpStatusCode.ServiceUnavailable, "TEMPORARILY_UNAVAILABLE");

        Assert.Equal(["0 current"], await fixture.ReadCodesAsync(user));
    }

    [Fact]
    public async Task Nothing_changes_when_the_audit_record_cannot_be_written()
    {
        var (email, _, emailCode) = await RegisterAsync();
        var customer = await _db.AddCustomerAsync(CustomerStatus.Active);
        var token = await _db.AddTokenAsync(customer);
        await _http.RequestPinCodeAsync(token);
        var pinCode = (await _emails.TakeAsync(customer.Email!)).Code;
        // Old enough to be replaced by a new one.
        await _db.ExecuteAsync("UPDATE verification_codes SET created_at = created_at - interval '2 minutes'");
        // A right password is not audited itself, but it renews the concurrency stamp.
        string[] tables = ["customers", "users", "verification_codes", "pin_credentials", "audit_logs"];
        var state = string.Join(
            " UNION ALL ",
            tables.Select(t => $"SELECT '{t}' || (to_jsonb(t) - 'concurrency_stamp')::text AS state FROM {t} t")) + " ORDER BY 1";
        var before = await _db.QueryAsync(state);

        await _db.ExecuteAsync("REVOKE INSERT ON audit_logs FROM paysync_app");
        try
        {
            await AssertFailedAsync(_http.RegisterAsync(NewEmail()));
            await AssertFailedAsync(_http.ResendEmailCodeAsync(email));
            await AssertFailedAsync(_http.VerifyEmailAsync(email, CodeFixture.Wrong(emailCode)));
            await AssertFailedAsync(_http.VerifyEmailAsync(email, emailCode));
            await AssertFailedAsync(_http.RequestPinCodeAsync(token, "wrong password"));
            await AssertFailedAsync(_http.RequestPinCodeAsync(token));
            await AssertFailedAsync(_http.SetPinAsync(token, CodeFixture.Wrong(pinCode), "482915"));
            await AssertFailedAsync(_http.SetPinAsync(token, pinCode, "482915"));
        }
        finally
        {
            await _db.ExecuteAsync("GRANT INSERT ON audit_logs TO paysync_app");
        }

        Assert.Equal(before, await _db.QueryAsync(state));
        Assert.Equal(HttpStatusCode.NoContent, (await _http.VerifyEmailAsync(email, emailCode)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _http.SetPinAsync(token, pinCode, "482915")).StatusCode);

        static async Task AssertFailedAsync(Task<HttpResponseMessage> request) =>
            await (await request).AssertProblemAsync(HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
    }

    [Fact]
    public async Task Log_and_audit_contain_no_code_or_email()
    {
        var (email, _, code) = await RegisterAsync();
        await _http.VerifyEmailAsync(email, CodeFixture.Wrong(code));
        await _http.VerifyEmailAsync(email, code);
        await fixture.Api.WaitForLogAsync("Request finished");

        var log = fixture.Api.Output;
        var audit = string.Join('\n', await _db.QueryAsync("SELECT concat_ws(' ', action, entity_type, details) FROM audit_logs"));
        Assert.Contains("VerificationCodeRejected", audit);
        // Six digits can be part of a timestamp or an ID, so the code must not be part of a longer number.
        Assert.DoesNotMatch($"(?<![0-9a-fA-F.]){code}(?![0-9a-fA-F])", log);
        Assert.DoesNotContain(code, audit);
        foreach (var secret in new[] { email, "@example.test", AuthDatabase.Password, TestKeys.Code, TestKeys.Pin })
        {
            Assert.DoesNotContain(secret, log, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, audit, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Email_server_that_does_not_answer_costs_only_the_email()
    {
        // Accepts connections (through its backlog) but never replies.
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        using var api = await ApiClient.StartAsync(
            _db.AppConnection,
            settings: [("Smtp__Port", $"{((IPEndPoint)silent.LocalEndpoint).Port}"), ("Smtp__TimeoutSeconds", "1")]);
        using var http = new HttpClient { BaseAddress = api.BaseAddress };

        Assert.Equal(HttpStatusCode.Created, (await http.RegisterAsync(NewEmail())).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await http.RegisterAsync(NewEmail())).StatusCode);

        // The second one shows that the sender goes on after a failure.
        await api.WaitForLogAsync("A code could not be emailed", count: 2);
        Assert.DoesNotContain("@example.test", api.Output);
    }

    [Fact]
    public void Full_email_queue_neither_waits_nor_fails()
    {
        // Not started, so nothing empties the queue, which holds 100 emails.
        using var sender = new CodeEmailSender(
            Options.Create(new SmtpOptions()), TimeProvider.System, NullLogger<CodeEmailSender>.Instance);

        for (var i = 0; i < 101; i++)
        {
            sender.Enqueue("a@example.test", VerificationPurpose.PinSetup, "482915", DateTimeOffset.MaxValue);
        }
    }

    [Fact]
    public async Task Code_that_expired_in_the_queue_is_not_emailed()
    {
        using var emails = new SmtpCatcher();
        using var log = new LogCatcher();
        using var logs = LoggerFactory.Create(builder => builder.AddProvider(log));
        using var sender = new CodeEmailSender(
            Options.Create(new SmtpOptions { Host = "127.0.0.1", Port = emails.Port, From = "no-reply@example.test" }),
            TimeProvider.System,
            logs.CreateLogger<CodeEmailSender>());
        var now = DateTimeOffset.UtcNow;
        sender.Enqueue("a@example.test", VerificationPurpose.PinSetup, "482915", now);
        sender.Enqueue("a@example.test", VerificationPurpose.PinSetup, "591827", now.AddMinutes(1));

        await sender.StartAsync(Ct);

        // Emails keep their order, so the expired code would be in the first one.
        Assert.Equal("591827", (await emails.TakeAsync("a@example.test")).Code);
        await sender.StopAsync(Ct);
        Assert.Contains("A code expired before it could be emailed.", log.Output);
        Assert.DoesNotContain("482915", log.Output);
        Assert.DoesNotContain("@example.test", log.Output);
    }

    private static string NewEmail() => $"o'neil+{Guid.NewGuid():N}@example.test";

    private async Task<(string Email, Guid UserId, string Code)> RegisterAsync()
    {
        var email = NewEmail();
        Assert.Equal(HttpStatusCode.Created, (await _http.RegisterAsync(email)).StatusCode);
        return (email, await FindUserAsync(email), (await _emails.TakeAsync(email)).Code);
    }

    private async Task<Guid> FindUserAsync(string email) =>
        Guid.Parse((await _db.QueryAsync($"SELECT id FROM users WHERE email = '{email.Replace("'", "''")}'")).Single());

    private Task SetStatusAsync(Guid customerId, CustomerStatus status) =>
        _db.ExecuteAsync($"UPDATE customers SET status = '{status}' WHERE id = '{customerId}'");

    private async Task AssertLoginAsync(string email, HttpStatusCode status, string code) =>
        await (await _http.LoginAsync(email, AuthDatabase.Password)).AssertProblemAsync(status, code);

    private async Task AssertHashAsync(Guid userId, string purpose, string code)
    {
        var row = JsonSerializer.Deserialize<JsonElement>((await _db.QueryAsync(
            $"""
            SELECT json_build_object('id', id, 'hash', encode(code_hash, 'hex'), 'key', code_key_id,
                'valid', expires_at - created_at = interval '10 minutes')
            FROM verification_codes WHERE user_id = '{userId}' AND purpose = '{purpose}'
            """)).Single());

        Assert.True(row.GetProperty("valid").GetBoolean());
        Assert.Equal("k1", row.GetProperty("key").GetString());
        Assert.Equal(
            Convert.ToHexStringLower(TestKeys.ComputeMac(
                TestKeys.Code, "code-v1", "k1", row.GetProperty("id").GetString()!, $"{userId}", purpose, code)),
            row.GetProperty("hash").GetString());
    }
}
