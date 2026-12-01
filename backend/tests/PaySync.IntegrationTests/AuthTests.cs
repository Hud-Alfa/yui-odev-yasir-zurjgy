using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Npgsql;
using PaySync.Domain.Customers;

namespace PaySync.IntegrationTests;

// Runs against the real Api process, connected as paysync_app. Logout accepts every role, so
// it also shows which sessions are let in.
public sealed class AuthTests(AuthTests.Fixture fixture) : IClassFixture<AuthTests.Fixture>
{
    private readonly AuthDatabase _db = fixture.Database;
    private readonly HttpClient _http = fixture.Http;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Admin_logs_in_and_out_as_the_app_role()
    {
        Assert.Equal("paysync_app", new NpgsqlConnectionStringBuilder(_db.AppConnection).Username);
        var admin = await _db.AddAdminAsync();

        var login = await _http.LoginAsync(admin.Email!.ToUpperInvariant(), AuthDatabase.Password);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        AssertNoStore(login);
        var body = await login.ReadJsonAsync();
        var expiresAt = body.GetProperty("expiresAt").GetDateTimeOffset();
        Assert.Equal(0, expiresAt.Ticks % TimeSpan.TicksPerSecond);
        Assert.InRange(expiresAt - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(29), TimeSpan.FromMinutes(30));

        var token = body.GetProperty("accessToken").GetString()!;
        var claims = TestJwt.ReadClaims(token);
        Assert.Equal(
            ["aud", "exp", "iat", "iss", "nbf", "sid", "sub"],
            claims.EnumerateObject().Select(c => c.Name).Order(StringComparer.Ordinal));
        Assert.Equal(expiresAt.ToUnixTimeSeconds(), claims.GetProperty("exp").GetInt64());
        Assert.Equal(admin.Id, claims.GetProperty("sub").GetGuid());
        var sessionId = claims.GetProperty("sid").GetGuid();
        Assert.Equal(
            [$"{admin.Id} {expiresAt.ToUnixTimeSeconds()}.000000 open"],
            await _db.QueryAsync(
                $"""
                SELECT concat_ws(' ', user_id, extract(epoch FROM expires_at), coalesce(revocation_reason, 'open'))
                FROM sessions WHERE id = '{sessionId}'
                """));

        var logout = await _http.LogoutAsync(token);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        AssertNoStore(logout);
        Assert.Equal(
            ["Logout true"],
            await _db.QueryAsync(
                $"SELECT concat_ws(' ', revocation_reason, (revoked_at >= created_at)::text) FROM sessions WHERE id = '{sessionId}'"));

        // The token itself has not expired, only its session is closed.
        var reuse = await _http.LogoutAsync(token);
        await reuse.AssertProblemAsync(HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        AssertNoStore(reuse);

        Assert.Equal(
            ["LoginSucceeded 127.0.0.1", "LoggedOut 127.0.0.1"],
            await _db.QueryAsync(
                $"""
                SELECT action || ' ' || host(client_ip) FROM audit_logs
                WHERE actor_user_id = '{admin.Id}' AND entity_type = 'Session' AND entity_id = '{sessionId}'
                ORDER BY id
                """));
    }

    [Fact]
    public async Task Logout_closes_only_its_own_session()
    {
        var admin = await _db.AddAdminAsync();
        var first = await _db.AddTokenAsync(admin);
        var second = await _db.AddTokenAsync(admin);

        Assert.Equal(HttpStatusCode.NoContent, (await _http.LogoutAsync(first)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _http.LogoutAsync(second)).StatusCode);
    }

    [Fact]
    public async Task Failed_logins_look_the_same_and_are_audited_without_the_email()
    {
        var admin = await _db.AddAdminAsync();
        // Without the right password, the state of the customer makes no difference.
        var customer = await _db.AddCustomerAsync(CustomerStatus.Rejected, emailConfirmed: false);
        (string Email, string Password, string? EntityId)[] attempts =
        [
            ("nobody@example.test", AuthDatabase.Password, null),
            (admin.Email!, "wrong password", admin.Id.ToString()),
            (customer.Email!, "wrong password", customer.Id.ToString()),
        ];

        foreach (var (email, password, entityId) in attempts)
        {
            var response = await _http.LoginAsync(email, password);

            var problem = await response.AssertProblemAsync(HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
            AssertNoStore(response);
            Assert.Equal(
                ["code", "status", "title", "traceId", "type"],
                problem.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
            // The trace ID leads from the response to the audit record.
            Assert.Equal(
                [$"LoginFailed no-actor {entityId ?? "no-entity"} no-details"],
                await _db.QueryAsync(
                    $"""
                    SELECT concat_ws(' ', action, coalesce(actor_user_id::text, 'no-actor'),
                        coalesce(entity_id::text, 'no-entity'), coalesce(details::text, 'no-details'))
                    FROM audit_logs WHERE trace_id = '{problem.GetProperty("traceId").GetString()}'
                    """));
        }

        Assert.Equal(["0"], await _db.QueryAsync(
            $"SELECT count(*) FROM sessions WHERE user_id IN ('{admin.Id}', '{customer.Id}')"));
    }

    [Theory]
    [InlineData("{}", "email,password")]
    [InlineData("""{"email":"a@example.test","password":""}""", "password")]
    [InlineData("""{"email":"a\u0000@example.test","password":"x"}""", "email")]
    // .NET cannot normalize this character.
    [InlineData("""{"email":"a\ufffe@example.test","password":"x"}""", "email")]
    [InlineData("""{"email":"\ud800","password":"x"}""", "$.email,request")]
    [InlineData("""{"email":1,"password":"x"}""", "$.email,request")]
    [InlineData("not json", "$,request")]
    public async Task Invalid_login_request_is_rejected(string body, string fields)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");

        var response = await _http.PostAsync("/api/v1/auth/login", content, Ct);

        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(
            fields.Split(','),
            problem.GetProperty("errors").EnumerateObject().Select(e => e.Name).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(257, 1)]
    [InlineData(1, 129)]
    public async Task Too_long_login_fields_are_rejected(int email, int password)
    {
        var response = await _http.LoginAsync(new string('a', email), new string('a', password));

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Framework_errors_are_problems_too()
    {
        await (await _http.GetAsync("/api/v1/missing", Ct)).AssertProblemAsync(HttpStatusCode.NotFound, "NOT_FOUND");
        await (await _http.GetAsync("/api/v1/auth/login", Ct))
            .AssertProblemAsync(HttpStatusCode.MethodNotAllowed, "VALIDATION_FAILED");
        using var large = new StringContent(new string(' ', 65 * 1024), Encoding.UTF8, "application/json");
        await (await _http.PostAsync("/api/v1/auth/login", large, Ct))
            .AssertProblemAsync(HttpStatusCode.RequestEntityTooLarge, "VALIDATION_FAILED");
        using var text = new StringContent("{}", Encoding.UTF8, "text/plain");
        await (await _http.PostAsync("/api/v1/auth/login", text, Ct))
            .AssertProblemAsync(HttpStatusCode.UnsupportedMediaType, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Login_body_that_stalls_times_out()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        // HttpClient would wait until it has sent the whole body.
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(_http.BaseAddress!.Host, _http.BaseAddress.Port, timeout.Token);
        await using var stream = tcp.GetStream();
        await stream.WriteAsync(
            Encoding.ASCII.GetBytes(
                "POST /api/v1/auth/login HTTP/1.1\r\nHost: localhost\r\n"
                + "Content-Type: application/json\r\nContent-Length: 9\r\n\r\n{"),
            timeout.Token);

        using var reader = new StreamReader(stream);
        Assert.Equal("HTTP/1.1 408 Request Timeout", await reader.ReadLineAsync(timeout.Token));
        string? line;
        do
        {
            line = await reader.ReadLineAsync(timeout.Token);
        }
        while (line is not null && !line.StartsWith('{'));

        Assert.Contains("\"code\":\"VALIDATION_FAILED\"", line);
    }

    [Fact]
    public async Task Logout_reads_only_a_form_body()
    {
        var token = await _db.AddTokenAsync(await _db.AddAdminAsync());
        var large = new string('a', 65 * 1024);

        // Not a 413: MVC turns every error while it reads a form into a 400.
        await (await SendAsync(large, "application/x-www-form-urlencoded"))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        // The boundary is missing.
        await (await SendAsync("x", "multipart/form-data"))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        // The session is still open, and any other body is ignored.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(large, "application/json")).StatusCode);

        async Task<HttpResponseMessage> SendAsync(string body, string contentType)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
            request.Headers.Authorization = new("Bearer", token);
            request.Content = new StringContent(body, Encoding.UTF8, contentType);
            return await _http.SendAsync(request, Ct);
        }
    }

    [Theory]
    [InlineData("no token")]
    [InlineData("not a token")]
    [InlineData("changed claims")]
    [InlineData("changed signature")]
    [InlineData("other key")]
    [InlineData("unsigned")]
    [InlineData("HS512")]
    [InlineData("expired one second ago")]
    [InlineData("not valid yet")]
    [InlineData("without expiry")]
    [InlineData("other issuer")]
    [InlineData("other audience")]
    [InlineData("user of another session")]
    [InlineData("unknown session")]
    [InlineData("without session")]
    [InlineData("malformed session")]
    [InlineData("without user")]
    public async Task Invalid_token_is_rejected_although_its_session_is_open(string problem)
    {
        var admin = await _db.AddAdminAsync();
        var other = await _db.AddAdminAsync();
        var sessionId = await _db.AddSessionAsync(admin);
        var claims = TestJwt.Claims(admin.Id, sessionId);
        var valid = TestJwt.Create(claims);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        string With(string claim, object value) => TestJwt.Create(new(claims) { [claim] = value });
        string Without(string claim) => TestJwt.Create(new(claims.Where(c => c.Key != claim)));

        var parts = valid.Split('.');
        var token = problem switch
        {
            "no token" => null,
            "not a token" => "abc",
            "changed claims" => $"{parts[0]}.{TestJwt.Encode(new Dictionary<string, object>(claims) { ["sub"] = other.Id })}.{parts[2]}",
            "changed signature" => $"{parts[0]}.{parts[1]}.{(parts[2][0] == 'A' ? 'B' : 'A')}{parts[2][1..]}",
            "other key" => TestJwt.Create(claims, key: Convert.ToBase64String(new byte[32])),
            "unsigned" => TestJwt.Create(claims, "none"),
            "HS512" => TestJwt.Create(claims, "HS512"),
            "expired one second ago" => With("exp", now - 1),
            "not valid yet" => With("nbf", now + 60),
            "without expiry" => Without("exp"),
            "other issuer" => With("iss", "someone-else"),
            "other audience" => With("aud", "someone-else"),
            "user of another session" => With("sub", other.Id),
            "unknown session" => With("sid", Guid.CreateVersion7()),
            "without session" => Without("sid"),
            "malformed session" => With("sid", "1 OR 1=1"),
            "without user" => Without("sub"),
            _ => throw new ArgumentOutOfRangeException(nameof(problem)),
        };

        var response = await _http.LogoutAsync(token);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        AssertNoStore(response);
        // No hint about what was wrong with the token.
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
        // The same claims work once nothing is wrong with them.
        Assert.Equal(HttpStatusCode.NoContent, (await _http.LogoutAsync(valid)).StatusCode);
    }

    [Fact]
    public async Task Expired_session_is_rejected_although_the_token_is_still_valid()
    {
        var admin = await _db.AddAdminAsync();
        var sessionId = await _db.AddSessionAsync(admin, expiresIn: TimeSpan.FromSeconds(-1));

        var response = await _http.LogoutAsync(TestJwt.Create(TestJwt.Claims(admin.Id, sessionId)));

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
    }

    [Theory]
    [InlineData(CustomerStatus.Active, HttpStatusCode.NoContent)]
    [InlineData(CustomerStatus.Suspended, HttpStatusCode.NoContent)]
    [InlineData(CustomerStatus.PendingApproval, HttpStatusCode.Unauthorized)]
    [InlineData(CustomerStatus.Rejected, HttpStatusCode.Unauthorized)]
    public async Task Customer_status_decides_whether_a_session_is_accepted(CustomerStatus status, HttpStatusCode expected)
    {
        var token = await _db.AddTokenAsync(await _db.AddCustomerAsync(status));

        Assert.Equal(expected, (await _http.LogoutAsync(token)).StatusCode);
    }

    [Fact]
    public async Task Customer_status_is_read_again_on_every_request()
    {
        var customer = await _db.AddCustomerAsync(CustomerStatus.Active);
        var token = await _db.AddTokenAsync(customer);
        await _db.ExecuteAsync($"UPDATE customers SET status = 'Rejected' WHERE id = '{customer.CustomerId}'");

        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.LogoutAsync(token)).StatusCode);

        await _db.ExecuteAsync($"UPDATE customers SET status = 'Active' WHERE id = '{customer.CustomerId}'");
        Assert.Equal(HttpStatusCode.NoContent, (await _http.LogoutAsync(token)).StatusCode);
    }

    [Fact]
    public async Task Fifth_wrong_password_locks_the_account()
    {
        var admin = await _db.AddAdminAsync();
        for (var i = 0; i < 5; i++)
        {
            await (await _http.LoginAsync(admin.Email!, "wrong password"))
                .AssertProblemAsync(HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
        }

        // The right password gets the same answer while the account is locked.
        await (await _http.LoginAsync(admin.Email!, AuthDatabase.Password))
            .AssertProblemAsync(HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");

        Assert.Equal(["true"], await _db.QueryAsync(
            $"SELECT (lockout_end BETWEEN now() + interval '4 minutes' AND now() + interval '5 minutes')::text FROM users WHERE id = '{admin.Id}'"));
        Assert.Equal(
            ["LoginFailed 5", "LoginFailed LOCKED_OUT 1", "UserLockedOut 1"],
            await _db.QueryAsync(
                $"""
                SELECT concat_ws(' ', action, details->>'result', count(*)) FROM audit_logs
                WHERE entity_type = 'User' AND entity_id = '{admin.Id}' AND actor_user_id IS NULL
                GROUP BY action, details ORDER BY 1
                """));

        await _db.ExecuteAsync($"UPDATE users SET lockout_end = now() - interval '1 second' WHERE id = '{admin.Id}'");
        Assert.Equal(HttpStatusCode.OK, (await _http.LoginAsync(admin.Email!, AuthDatabase.Password)).StatusCode);
    }

    [Fact]
    public async Task Parallel_wrong_passwords_are_all_counted_and_a_login_resets_the_count()
    {
        var admin = await _db.AddAdminAsync();
        var count = $"SELECT access_failed_count FROM users WHERE id = '{admin.Id}'";

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => _http.LoginAsync(admin.Email!, "wrong password")));
        Assert.Equal(["4"], await _db.QueryAsync(count));

        Assert.Equal(HttpStatusCode.OK, (await _http.LoginAsync(admin.Email!, AuthDatabase.Password)).StatusCode);
        Assert.Equal(["0"], await _db.QueryAsync(count));
    }

    [Theory]
    [InlineData("password_hash = password_hash || 'x'")]
    [InlineData("security_stamp = 'changed'")]
    [InlineData("lockout_end = now() + interval '5 minutes'")]
    public async Task Login_waits_for_the_user_row_and_checks_it_again(string change)
    {
        var admin = await _db.AddAdminAsync();
        Task<HttpResponseMessage> login;
        await using (var blocker = await _db.OpenAsync())
        {
            await blocker.ExecuteAsync($"UPDATE users SET {change} WHERE id = '{admin.Id}'");
            login = _http.LoginAsync(admin.Email!, AuthDatabase.Password);
            await blocker.WaitForBlockedAsync();
            Assert.False(login.IsCompleted);
            await blocker.ExecuteAsync("COMMIT");
        }

        await (await login).AssertProblemAsync(HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
        Assert.Equal(["0"], await _db.QueryAsync($"SELECT count(*) FROM sessions WHERE user_id = '{admin.Id}'"));
    }

    [Fact]
    public async Task Wrong_password_is_counted_although_the_client_disconnects()
    {
        var admin = await _db.AddAdminAsync();
        using var disconnect = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using (var blocker = await _db.OpenAsync())
        {
            await blocker.ExecuteAsync($"UPDATE users SET lockout_enabled = true WHERE id = '{admin.Id}'");
            var login = _http.PostAsJsonAsync(
                "/api/v1/auth/login", new { email = admin.Email, password = "wrong password" }, disconnect.Token);
            await blocker.WaitForBlockedAsync();
            // Closes the socket. The wait gives the Api time to notice and to cancel its work.
            await disconnect.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => login);
            await Task.Delay(TimeSpan.FromSeconds(1), Ct);
            await blocker.ExecuteAsync("COMMIT");
        }

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (await _db.QueryAsync($"SELECT access_failed_count FROM users WHERE id = '{admin.Id}'") is not ["1"])
        {
            Assert.True(DateTime.UtcNow < deadline, "The wrong password was not counted.");
            await Task.Delay(50, Ct);
        }

        Assert.Equal(["LoginFailed"], await _db.QueryAsync(
            $"SELECT action FROM audit_logs WHERE entity_id = '{admin.Id}'"));
    }

    [Fact]
    public async Task Failed_logout_does_not_log_the_message_of_the_database()
    {
        var token = await _db.AddTokenAsync(await _db.AddAdminAsync());
        await _db.ExecuteAsync("REVOKE UPDATE (revoked_at, revocation_reason) ON sessions FROM paysync_app");
        try
        {
            await (await _http.LogoutAsync(token))
                .AssertProblemAsync(HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
        }
        finally
        {
            await _db.ExecuteAsync("GRANT UPDATE (revoked_at, revocation_reason) ON sessions TO paysync_app");
        }

        // Logged after everything else about the request.
        await fixture.Api.WaitForLogAsync("/api/v1/auth/logout - 500");
        Assert.DoesNotContain("permission denied", fixture.Api.Output);
    }

    [Fact]
    public async Task Log_and_audit_contain_no_credentials()
    {
        var admin = await _db.AddAdminAsync();
        var login = await _http.LoginAsync(admin.Email!, AuthDatabase.Password);
        var token = (await login.ReadJsonAsync()).GetProperty("accessToken").GetString()!;
        await _http.LoginAsync(admin.Email!, "wrong-password-marker");
        await _http.LoginAsync("unknown-marker@example.test", "wrong-password-marker");
        await _http.LogoutAsync(token[..^5]);
        await _http.LogoutAsync(token);
        // Also covers a request that fails in the database.
        await _db.ExecuteAsync("REVOKE INSERT ON audit_logs FROM paysync_app");
        string traceId;
        try
        {
            var failed = await (await _http.LoginAsync(admin.Email!, AuthDatabase.Password))
                .AssertProblemAsync(HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
            traceId = failed.GetProperty("traceId").GetString()!;
        }
        finally
        {
            await _db.ExecuteAsync("GRANT INSERT ON audit_logs TO paysync_app");
        }

        await fixture.Api.WaitForLogAsync("Request failed");
        var log = fixture.Api.Output;
        Assert.Contains(
            log.Split(Environment.NewLine),
            line => line.Contains("Request failed") && line.Contains($"\"TraceId\":\"{traceId}\"") && line.Contains("42501"));
        var audit = string.Join('\n', await _db.QueryAsync("SELECT a::text FROM audit_logs a"));
        Assert.Contains("LoginSucceeded", audit);
        string[] secrets =
        [
            AuthDatabase.Password, "wrong-password-marker", "unknown-marker", admin.Email!, admin.PasswordHash!,
            admin.SecurityStamp!, token, token.Split('.')[1], token.Split('.')[2], TestJwt.Key,
            new NpgsqlConnectionStringBuilder(_db.AppConnection).Password!,
        ];
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, log, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, audit, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void AssertNoStore(HttpResponseMessage response) =>
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());

    public sealed class Fixture : IAsyncLifetime
    {
        private ApiProcess? _api;

        public AuthDatabase Database { get; } = new();

        public HttpClient Http { get; } = new();

        internal ApiProcess Api => _api ?? throw new InvalidOperationException("Not initialized.");

        public async ValueTask InitializeAsync()
        {
            await Database.InitializeAsync();
            _api = await ApiClient.StartAsync(Database.AppConnection);
            Http.BaseAddress = _api.BaseAddress;
        }

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            _api?.Dispose();
            await Database.DisposeAsync();
        }
    }
}
