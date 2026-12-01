using System.Net;
using System.Text.Json;

namespace PaySync.IntegrationTests;

public sealed class ApiSettingsTests(AuthDatabase db) : IClassFixture<AuthDatabase>
{
    private const string Origin = "https://app.example.test";

    private static Task<JsonElement>? s_document;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    // 31 bytes.
    [InlineData("c2VjcmV0LXNlY3JldC1zZWNyZXQtc2VjcmV0LTEyMw==")]
    [InlineData("not-base64-but-longer-than-thirty-two-characters")]
    public async Task Api_refuses_to_start_without_a_strong_jwt_key(string? key)
    {
        var (exitCode, output) = await ApiProcess.RunToExitAsync(db.AppConnection, [], ("Jwt__SigningKey", key));

        Assert.NotEqual(0, exitCode);
        Assert.Contains("Jwt:SigningKey must be Base64 for at least 32 random bytes", output);
        Assert.DoesNotContain("Now listening", output);
        if (!string.IsNullOrEmpty(key))
        {
            Assert.DoesNotContain(key, output);
        }
    }

    [Theory]
    [InlineData("CodeKeys", null)]
    [InlineData("PinKeys", null)]
    // 31 bytes.
    [InlineData("CodeKeys", "c2VjcmV0LXNlY3JldC1zZWNyZXQtc2VjcmV0LTEyMw==")]
    [InlineData("PinKeys", "c2VjcmV0LXNlY3JldC1zZWNyZXQtc2VjcmV0LTEyMw==")]
    public async Task Api_refuses_to_start_without_a_strong_code_or_pin_key(string section, string? key)
    {
        var (exitCode, output) = await ApiProcess.RunToExitAsync(db.AppConnection, [], ($"{section}__Keys__k1", key));

        Assert.NotEqual(0, exitCode);
        Assert.Contains($"{section}:Keys must have an entry for ActiveId", output);
        Assert.DoesNotContain("Now listening", output);
        if (key is not null)
        {
            Assert.DoesNotContain(key, output);
        }
    }

    [Theory]
    [InlineData("Cors__AllowedOrigins__0", "*")]
    [InlineData("Cors__AllowedOrigins__0", "https://*.example.test")]
    [InlineData("Cors__AllowedOrigins__0", "https://app.example.test/")]
    [InlineData("Cors__AllowedOrigins__0", "null")]
    [InlineData("RateLimits__PerIpPerMinute", "0")]
    [InlineData("RateLimits__PerUserPerMinute", "0")]
    [InlineData("Jwt__LifetimeMinutes", "0")]
    [InlineData("Jwt__LifetimeMinutes", "121")]
    [InlineData("CodeKeys__ActiveId", "k2")]
    [InlineData("PinKeys__ActiveId", "k2")]
    [InlineData("Smtp__Host", "")]
    [InlineData("Smtp__From", "no-reply@example.test, other@example.test")]
    [InlineData("Jwt__Issuer", "")]
    [InlineData("Jwt__Audience", "")]
    [InlineData("Limits__SystemMaxTransactionLimit", "0")]
    // Means 50 here, not 50 thousand.
    [InlineData("Limits__SystemMaxTransactionLimit", "50.000")]
    [InlineData("Limits__SystemMaxTransactionLimit", "100000000000000000")]
    [InlineData("Limits__MaxOpenAccounts", "0")]
    [InlineData("Limits__MaxPinAttempts", "0")]
    [InlineData("Limits__MaxPage", "0")]
    public async Task Api_refuses_to_start_with_an_unsafe_setting(string name, string value)
    {
        var (exitCode, output) = await ApiProcess.RunToExitAsync(db.AppConnection, [], (name, value));

        Assert.NotEqual(0, exitCode);
        Assert.Contains("OptionsValidationException", output);
        Assert.DoesNotContain("Now listening", output);
    }

    [Fact]
    public async Task Jwt_lifetime_can_be_changed()
    {
        var admin = await db.AddAdminAsync();
        using var api = await ApiClient.StartAsync(db.AppConnection, settings: ("Jwt__LifetimeMinutes", "5"));
        using var http = new HttpClient { BaseAddress = api.BaseAddress };

        var body = await (await http.LoginAsync(admin.Email!, AuthDatabase.Password)).ReadJsonAsync();

        Assert.InRange(
            body.GetProperty("expiresAt").GetDateTimeOffset() - DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Login_is_limited_by_ip_and_ignores_forwarded_headers()
    {
        var admin = await db.AddAdminAsync();
        var token = await db.AddTokenAsync(admin);
        using var api = await ApiClient.StartAsync(
            db.AppConnection, settings: [("RateLimits__PerIpPerMinute", "2"), ("Cors__AllowedOrigins__0", Origin)]);
        using var http = new HttpClient { BaseAddress = api.BaseAddress };
        http.DefaultRequestHeaders.Add("Origin", Origin);
        await http.LoginAsync("one@example.test", "wrong password");
        await http.LoginAsync("two@example.test", "wrong password");

        http.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.7");
        var response = await http.LoginAsync(admin.Email!, AuthDatabase.Password);

        await response.AssertProblemAsync(HttpStatusCode.TooManyRequests, "RATE_LIMITED");
        Assert.InRange(response.Headers.RetryAfter!.Delta!.Value, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(60));
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        // Otherwise a browser could not read the error or Retry-After.
        Assert.Equal([Origin], response.Headers.GetValues("Access-Control-Allow-Origin"));
        Assert.Equal(["2"], await db.QueryAsync(
            "SELECT count(*) FROM audit_logs WHERE entity_id IS NULL AND action = 'LoginFailed'"));
        // Other endpoints do not share the limit.
        Assert.Equal(HttpStatusCode.NoContent, (await http.LogoutAsync(token)).StatusCode);
    }

    [Fact]
    public async Task Cors_allows_only_the_listed_origin_and_headers()
    {
        using var api = await ApiClient.StartAsync(null, settings: ("Cors__AllowedOrigins__0", Origin));
        using var http = new HttpClient { BaseAddress = api.BaseAddress };

        var preflight = await SendAsync(http, HttpMethod.Options, Origin);
        Assert.Equal(HttpStatusCode.NoContent, preflight.StatusCode);
        Assert.Equal([Origin], preflight.Headers.GetValues("Access-Control-Allow-Origin"));
        Assert.Equal(
            ["Authorization,Content-Type,Idempotency-Key"], preflight.Headers.GetValues("Access-Control-Allow-Headers"));
        Assert.False(preflight.Headers.Contains("Access-Control-Allow-Credentials"));

        var actual = await SendAsync(http, HttpMethod.Post, Origin);
        Assert.Equal(HttpStatusCode.Unauthorized, actual.StatusCode);
        Assert.Equal([Origin], actual.Headers.GetValues("Access-Control-Allow-Origin"));
        Assert.Equal(
            ["Location,Retry-After,Content-Disposition"], actual.Headers.GetValues("Access-Control-Expose-Headers"));
        Assert.False(actual.Headers.Contains("Access-Control-Allow-Credentials"));

        string[] otherOrigins =
            ["https://other.example.test", "http://app.example.test", "https://app.example.test:8443", "null"];
        foreach (var other in otherOrigins)
        {
            Assert.False((await SendAsync(http, HttpMethod.Options, other)).Headers.Contains("Access-Control-Allow-Origin"));
            Assert.False((await SendAsync(http, HttpMethod.Post, other)).Headers.Contains("Access-Control-Allow-Origin"));
        }
    }

    [Fact]
    public async Task Cors_allows_no_origin_by_default()
    {
        using var api = await ApiClient.StartAsync(null);
        using var http = new HttpClient { BaseAddress = api.BaseAddress };

        Assert.False((await SendAsync(http, HttpMethod.Options, Origin)).Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Theory]
    [InlineData("Host=127.0.0.1;Password=top-secret;top-secret-tail=1", HttpStatusCode.InternalServerError, "INTERNAL_ERROR")]
    [InlineData(null, HttpStatusCode.InternalServerError, "INTERNAL_ERROR")]
    // Nothing listens on port 1.
    [InlineData(
        "Host=127.0.0.1;Port=1;Database=paysync;Username=paysync_app;Password=top-secret",
        HttpStatusCode.ServiceUnavailable, "TEMPORARILY_UNAVAILABLE")]
    public async Task Database_failure_gives_no_details(string? connection, HttpStatusCode status, string code)
    {
        using var api = await ApiClient.StartAsync(connection);
        using var http = new HttpClient { BaseAddress = api.BaseAddress };
        var claims = TestJwt.Claims(Guid.CreateVersion7(), Guid.CreateVersion7());

        var login = await (await http.LoginAsync("a@example.test", "password-marker")).AssertProblemAsync(status, code);
        Assert.False(login.TryGetProperty("detail", out _));
        // An unchecked session must not be let in.
        await (await http.LogoutAsync(TestJwt.Create(claims))).AssertProblemAsync(status, code);

        await api.WaitForLogAsync("Request failed", count: 2);
        Assert.DoesNotContain("top-secret", api.Output);
        Assert.DoesNotContain("password-marker", api.Output);
    }

    [Fact]
    public async Task Docs_are_served_in_development()
    {
        using var api = await ApiClient.StartAsync(null, "Development");
        using var http = new HttpClient { BaseAddress = api.BaseAddress };

        var document = JsonSerializer.Deserialize<JsonElement>(await http.GetStringAsync("/openapi/v1.json", Ct));
        var scheme = document.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.Equal("http", scheme.GetProperty("type").GetString());
        Assert.Equal("bearer", scheme.GetProperty("scheme").GetString());
        Assert.False(document.TryGetProperty("security", out _));
        var paths = document.GetProperty("paths");
        Assert.Equal(
            [
                "/api/v1/accounts/{id} get", "/api/v1/accounts/{id}/status patch",
                "/api/v1/auth/email-verification post", "/api/v1/auth/email-verification/resend post",
                "/api/v1/auth/login post", "/api/v1/auth/logout post",
                "/api/v1/customers get", "/api/v1/customers post",
                "/api/v1/customers/{id} get", "/api/v1/customers/{id} put",
                "/api/v1/customers/{id}/accounts get", "/api/v1/customers/{id}/accounts post",
                "/api/v1/customers/{id}/approve post", "/api/v1/customers/{id}/reactivate post",
                "/api/v1/customers/{id}/reject post", "/api/v1/customers/{id}/suspend post",
                "/api/v1/me get", "/api/v1/me/pin post", "/api/v1/me/pin/codes post",
                "/api/v1/me/transaction-limit put",
            ],
            paths.EnumerateObject()
                .SelectMany(p => p.Value.EnumerateObject().Select(method => $"{p.Name} {method.Name}"))
                .Order(StringComparer.Ordinal));
        Assert.False(paths.GetProperty("/api/v1/auth/login").GetProperty("post").TryGetProperty("security", out _));
        var requirement = Assert.Single(
            paths.GetProperty("/api/v1/auth/logout").GetProperty("post").GetProperty("security").EnumerateArray());
        Assert.Equal(["Bearer"], requirement.EnumerateObject().Select(s => s.Name));
        Assert.DoesNotContain("\"example", document.GetRawText());

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/scalar", Ct)).StatusCode);
        var page = await http.GetStringAsync("/scalar/", Ct);
        // Everything that talks to Scalar or stores something in the browser is off.
        foreach (var setting in new[]
        {
            "\"persistAuth\":false", "\"persistSelectedClient\":false", "\"telemetry\":false",
            "\"withDefaultFonts\":false", "\"showDeveloperTools\":\"never\"", "\"hideClientButton\":true",
            "\"agent\":{\"disabled\":true}", "\"mcp\":{\"disabled\":true}",
        })
        {
            Assert.Contains(setting, page);
        }

        Assert.DoesNotContain("proxyUrl", page);
        Assert.DoesNotContain("authentication", page);
        // No CDN: every URL on the page is relative, and the script comes from the Api.
        Assert.DoesNotContain("://", page);
        Assert.Contains("<script src=\"scalar.js\">", page);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/scalar/scalar.js", Ct)).StatusCode);
    }

    [Theory]
    [InlineData(
        "post auth/login", "Sign in with an email and password",
        "application/json LoginRequest, text/json LoginRequest, application/*+json LoginRequest", false,
        "200 application/json LoginResponse",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails INVALID_CREDENTIALS",
        "403 application/problem+json ProblemDetails EMAIL_NOT_VERIFIED, CUSTOMER_PENDING_APPROVAL, CUSTOMER_REJECTED",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "429 application/problem+json ProblemDetails RATE_LIMITED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "post auth/logout", "End the current session", null, true,
        "204",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "post auth/email-verification", "Verify an email address with the code that was sent to it",
        "application/json VerifyEmailRequest, text/json VerifyEmailRequest, application/*+json VerifyEmailRequest", false,
        "204",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "422 application/problem+json ProblemDetails VERIFICATION_CODE_INVALID",
        "429 application/problem+json ProblemDetails RATE_LIMITED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "post auth/email-verification/resend", "Ask for a new email verification code",
        "application/json ResendEmailCodeRequest, text/json ResendEmailCodeRequest, application/*+json ResendEmailCodeRequest", false,
        "202",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "429 application/problem+json ProblemDetails RATE_LIMITED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "post customers", "Register a customer, who then verifies the email and waits for approval",
        "application/json RegisterRequest, text/json RegisterRequest, application/*+json RegisterRequest", false,
        "201 application/json RegisterResponse",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "409 application/problem+json ProblemDetails EMAIL_ALREADY_REGISTERED",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "429 application/problem+json ProblemDetails RATE_LIMITED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "get me", "Get the signed-in user", null, true,
        "200 application/json MeResponse",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "post me/pin/codes", "Ask for the emailed code that is needed to set the PIN",
        "application/json PinCodeRequest, text/json PinCodeRequest, application/*+json PinCodeRequest", true,
        "202",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "403 application/problem+json ProblemDetails FORBIDDEN",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "422 application/problem+json ProblemDetails PASSWORD_INCORRECT, PASSWORD_LOCKED, CUSTOMER_NOT_ACTIVE",
        "429 application/problem+json ProblemDetails RATE_LIMITED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "post me/pin", "Set the PIN, also when it was forgotten or locked",
        "application/json SetPinRequest, text/json SetPinRequest, application/*+json SetPinRequest", true,
        "204",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "403 application/problem+json ProblemDetails FORBIDDEN",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "422 application/problem+json ProblemDetails PASSWORD_INCORRECT, PASSWORD_LOCKED, VERIFICATION_CODE_INVALID, CUSTOMER_NOT_ACTIVE",
        "429 application/problem+json ProblemDetails RATE_LIMITED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "put me/transaction-limit", "Set the personal limit for one transfer or withdrawal",
        "application/json TransactionLimitRequest, text/json TransactionLimitRequest, application/*+json TransactionLimitRequest", true,
        "200 application/json TransactionLimitResponse",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "403 application/problem+json ProblemDetails FORBIDDEN",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "422 application/problem+json ProblemDetails PIN_NOT_SET, PIN_LOCKED, PIN_INCORRECT, CUSTOMER_NOT_ACTIVE",
        "429 application/problem+json ProblemDetails RATE_LIMITED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "get customers?customerNumber,email,name,page,pageSize,sort,status", "List the customers", null, true,
        "200 application/json CustomerPage",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "403 application/problem+json ProblemDetails FORBIDDEN",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "get customers/{id}", "Get a customer", null, true,
        "200 application/json CustomerProfile",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "404 application/problem+json ProblemDetails NOT_FOUND",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "put customers/{id}", "Update the name and phone of a customer",
        "application/json UpdateCustomerRequest, text/json UpdateCustomerRequest, application/*+json UpdateCustomerRequest", true,
        "200 application/json CustomerProfile",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "404 application/problem+json ProblemDetails NOT_FOUND",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "409 application/problem+json ProblemDetails CONCURRENCY_CONFLICT",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "post customers/{id}/approve", "Approve a customer who waits for approval", null, true,
        "200 application/json CustomerProfile",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "403 application/problem+json ProblemDetails FORBIDDEN",
        "404 application/problem+json ProblemDetails NOT_FOUND",
        "409 application/problem+json ProblemDetails INVALID_STATE_TRANSITION",
        "422 application/problem+json ProblemDetails EMAIL_NOT_VERIFIED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "post customers/{id}/reject", "Reject a customer who waits for approval, which is final",
        "application/json ReasonRequest, text/json ReasonRequest, application/*+json ReasonRequest", true,
        "200 application/json CustomerProfile",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "403 application/problem+json ProblemDetails FORBIDDEN",
        "404 application/problem+json ProblemDetails NOT_FOUND",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "409 application/problem+json ProblemDetails INVALID_STATE_TRANSITION",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "post customers/{id}/suspend", "Suspend an active customer, who can still sign in, read and update the profile",
        "application/json ReasonRequest, text/json ReasonRequest, application/*+json ReasonRequest", true,
        "200 application/json CustomerProfile",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "403 application/problem+json ProblemDetails FORBIDDEN",
        "404 application/problem+json ProblemDetails NOT_FOUND",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "409 application/problem+json ProblemDetails INVALID_STATE_TRANSITION",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "post customers/{id}/reactivate", "Reactivate a suspended customer",
        "application/json ReasonRequest, text/json ReasonRequest, application/*+json ReasonRequest", true,
        "200 application/json CustomerProfile",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "403 application/problem+json ProblemDetails FORBIDDEN",
        "404 application/problem+json ProblemDetails NOT_FOUND",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "409 application/problem+json ProblemDetails INVALID_STATE_TRANSITION",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "post customers/{id}/accounts", "Open an account for an active customer",
        "application/json OpenAccountRequest, text/json OpenAccountRequest, application/*+json OpenAccountRequest", true,
        "201 application/json AccountResponse",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "404 application/problem+json ProblemDetails NOT_FOUND",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "422 application/problem+json ProblemDetails CUSTOMER_NOT_ACTIVE, ACCOUNT_LIMIT_REACHED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "get customers/{id}/accounts?status", "List the accounts of a customer, also the closed ones, oldest first", null, true,
        "200 application/json AccountResponse[]",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "404 application/problem+json ProblemDetails NOT_FOUND",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "get accounts/{id}", "Get an account with its balance", null, true,
        "200 application/json AccountResponse",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "404 application/problem+json ProblemDetails NOT_FOUND",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    [InlineData(
        "patch accounts/{id}/status", "Make an account active or passive",
        "application/json AccountStatusRequest, text/json AccountStatusRequest, application/*+json AccountStatusRequest", true,
        "200 application/json AccountResponse",
        "400 application/problem+json ValidationProblemDetails VALIDATION_FAILED",
        "401 application/problem+json ProblemDetails UNAUTHENTICATED",
        "403 application/problem+json ProblemDetails FORBIDDEN",
        "404 application/problem+json ProblemDetails NOT_FOUND",
        "408 application/problem+json ProblemDetails VALIDATION_FAILED",
        "409 application/problem+json ProblemDetails INVALID_STATE_TRANSITION",
        "413 application/problem+json ProblemDetails VALIDATION_FAILED",
        "415 application/problem+json ProblemDetails VALIDATION_FAILED",
        "500 application/problem+json ProblemDetails INTERNAL_ERROR",
        "503 application/problem+json ProblemDetails TEMPORARILY_UNAVAILABLE")]
    public async Task Docs_describe_the_endpoints(
        string endpoint, string summary, string? request, bool needsToken, params string[] responses)
    {
        var document = await GetDocumentAsync();

        // The method and the path, then the names of the query parameters.
        var parts = endpoint.Split(' ', '?');
        var operation = document.GetProperty("paths").GetProperty($"/api/v1/{parts[1]}").GetProperty(parts[0]);
        Assert.Equal(summary, operation.GetProperty("summary").GetString());
        Assert.Equal(needsToken, operation.TryGetProperty("security", out _));
        // The only path parameter is the ID, and none of them takes an Idempotency-Key.
        Assert.Equal(
            [
                .. parts[1].Contains("{id}") ? ["path id"] : Array.Empty<string>(),
                .. parts.Length > 2 ? parts[2].Split(',').Select(p => $"query {p}") : [],
            ],
            operation.TryGetProperty("parameters", out var parameters)
                ? parameters.EnumerateArray().Select(p => $"{p.GetProperty("in")} {p.GetProperty("name")}")
                    .Order(StringComparer.Ordinal)
                : []);
        Assert.Equal(request, operation.TryGetProperty("requestBody", out var body) ? DescribeContent(body) : null);
        Assert.Equal(
            responses,
            operation.GetProperty("responses").EnumerateObject().Select(DescribeResponse).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("LoginRequest", "email,password", "email:string", "password:string")]
    [InlineData("LoginResponse", "accessToken,expiresAt", "accessToken:string", "expiresAt:string")]
    [InlineData("VerifyEmailRequest", "code,email", "code:string", "email:string")]
    [InlineData("ResendEmailCodeRequest", "email", "email:string")]
    [InlineData(
        "RegisterRequest", "email,firstName,lastName,password",
        "email:string", "firstName:string", "lastName:string", "password:string", "phone:null|string")]
    [InlineData(
        "RegisterResponse", "customerId,customerNumber,status",
        "customerId:string", "customerNumber:string", "status:CustomerStatus")]
    [InlineData(
        "MeResponse", "email,role,userId",
        "customerId:null|string", "customerStatus:null|CustomerStatus", "effectiveTransactionLimit:null|string",
        "email:string", "pinStatus:null|PinStatus", "role:UserRole", "systemMaxTransactionLimit:null|string",
        "transactionLimit:null|string", "userId:string")]
    [InlineData("TransactionLimitRequest", "amount,pin", "amount:string", "pin:string")]
    [InlineData(
        "TransactionLimitResponse", "effectiveTransactionLimit,systemMaxTransactionLimit,transactionLimit",
        "effectiveTransactionLimit:string", "systemMaxTransactionLimit:string", "transactionLimit:string")]
    [InlineData(
        "CustomerPage", "hasNext,items,page,pageSize",
        "hasNext:boolean", "items:CustomerProfile[]", "page:integer", "pageSize:integer")]
    [InlineData(
        "CustomerProfile", "createdAt,customerNumber,email,firstName,id,lastName,phone,status,version",
        "createdAt:string", "customerNumber:string", "email:string", "firstName:string", "id:string",
        "lastName:string", "phone:null|string", "status:CustomerStatus", "version:integer")]
    [InlineData(
        "UpdateCustomerRequest", "firstName,lastName,version",
        "firstName:string", "lastName:string", "phone:null|string", "version:null|integer")]
    [InlineData("ReasonRequest", "reason", "reason:string")]
    [InlineData("OpenAccountRequest", "currency", "currency:string")]
    [InlineData("AccountStatusRequest", "reason,status", "reason:string", "status:null|AccountStatus")]
    [InlineData(
        "AccountResponse", "accountNumber,balance,createdAt,currency,id,status",
        "accountNumber:string", "balance:string", "closedAt:null|string", "createdAt:string", "currency:string",
        "id:string", "status:AccountStatus")]
    [InlineData("PinCodeRequest", "password", "password:string")]
    [InlineData("SetPinRequest", "code,password,pin", "code:string", "password:string", "pin:string")]
    [InlineData(
        "ProblemDetails", "code,status,title,traceId,type",
        "code:string", "remainingAttempts:integer", "status:integer", "title:string", "traceId:string", "type:string")]
    // A 400 from the server itself has no errors, so the field is optional.
    [InlineData(
        "ValidationProblemDetails", "code,status,title,traceId,type",
        "code:string", "errors:object", "status:integer", "title:string", "traceId:string", "type:string")]
    public async Task Docs_describe_the_fields(string name, string required, params string[] fields)
    {
        var document = await GetDocumentAsync();

        var schema = document.GetProperty("components").GetProperty("schemas").GetProperty(name);
        Assert.Equal(
            required.Split(','),
            schema.GetProperty("required").EnumerateArray().Select(r => r.GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal(
            fields,
            schema.GetProperty("properties").EnumerateObject()
                .Select(p => $"{p.Name}:{DescribeType(p.Value)}").Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Docs_do_not_exist_outside_development(string environment)
    {
        using var api = await ApiClient.StartAsync(null, environment);
        using var http = new HttpClient { BaseAddress = api.BaseAddress };

        string[] paths = ["/openapi/v1.json", "/scalar", "/scalar/", "/scalar/v1", "/scalar/scalar.js"];
        foreach (var path in paths)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(path, Ct)).StatusCode);
        }
    }

    // Always the same, so one Api is enough for all tests. They run one after the other.
    private static Task<JsonElement> GetDocumentAsync() => s_document ??= ReadDocumentAsync();

    private static async Task<JsonElement> ReadDocumentAsync()
    {
        using var api = await ApiClient.StartAsync(null, "Development");
        using var http = new HttpClient { BaseAddress = api.BaseAddress };
        return JsonSerializer.Deserialize<JsonElement>(await http.GetStringAsync("/openapi/v1.json", Ct));
    }

    private static string DescribeContent(JsonElement element) => string.Join(", ", element
        .GetProperty("content").EnumerateObject()
        .Select(c => $"{c.Name} {DescribeType(c.Value.GetProperty("schema"))}"));

    // Enums are references to their own schema.
    private static string DescribeType(JsonElement schema)
    {
        if (schema.TryGetProperty("items", out var items))
        {
            return $"{DescribeType(items)}[]";
        }

        if (schema.TryGetProperty("type", out var type))
        {
            return type.ValueKind == JsonValueKind.Array ? string.Join('|', type.EnumerateArray()) : type.ToString();
        }

        return schema.TryGetProperty("$ref", out var reference)
            ? reference.ToString().Split('/')[^1]
            : string.Join('|', schema.GetProperty("oneOf").EnumerateArray().Select(DescribeType));
    }

    // The description of an error starts with its code.
    private static string DescribeResponse(JsonProperty response)
    {
        var content = response.Value.TryGetProperty("content", out _) ? $" {DescribeContent(response.Value)}" : "";
        var code = response.Name[0] < '4' ? "" : $" {response.Value.GetProperty("description").GetString()!.Split(':')[0]}";
        return response.Name + content + code;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpMethod method, string origin)
    {
        using var request = new HttpRequestMessage(method, "/api/v1/auth/logout");
        request.Headers.Add("Origin", origin);
        if (method == HttpMethod.Options)
        {
            request.Headers.Add("Access-Control-Request-Method", "POST");
            request.Headers.Add("Access-Control-Request-Headers", "authorization,x-other");
        }

        return await http.SendAsync(request, Ct);
    }
}
