using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace PaySync.IntegrationTests;

internal static class ApiClient
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<ApiProcess> StartAsync(
        string? connectionString, string environment = "Production", params (string Name, string? Value)[] settings)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        return await ApiProcess.StartAsync(
            connectionString, timeout.Token, environment, [("RateLimits__PerIpPerMinute", "1000"), .. settings]);
    }

    public static Task<HttpResponseMessage> LoginAsync(this HttpClient http, string email, string password) =>
        http.PostAsJsonAsync("/api/v1/auth/login", new { email, password }, Ct);

    public static Task<HttpResponseMessage> RegisterAsync(
        this HttpClient http, string email, string password = AuthDatabase.Password) =>
        http.PostAsJsonAsync(
            "/api/v1/customers", new { email, password, firstName = "Ada", lastName = "Yilmaz" }, Ct);

    public static Task<HttpResponseMessage> VerifyEmailAsync(this HttpClient http, string email, string code) =>
        http.PostAsJsonAsync("/api/v1/auth/email-verification", new { email, code }, Ct);

    public static Task<HttpResponseMessage> ResendEmailCodeAsync(this HttpClient http, string email) =>
        http.PostAsJsonAsync("/api/v1/auth/email-verification/resend", new { email }, Ct);

    public static Task<HttpResponseMessage> RequestPinCodeAsync(
        this HttpClient http, string token, string password = AuthDatabase.Password) =>
        http.SendAsync(HttpMethod.Post, "/api/v1/me/pin/codes", token, new { password });

    public static Task<HttpResponseMessage> SetPinAsync(
        this HttpClient http, string token, string code, string pin, string password = AuthDatabase.Password) =>
        http.SendAsync(HttpMethod.Post, "/api/v1/me/pin", token, new { password, code, pin });

    public static Task<HttpResponseMessage> LogoutAsync(this HttpClient http, string? token) =>
        http.SendAsync(HttpMethod.Post, "/api/v1/auth/logout", token);

    public static async Task<HttpResponseMessage> SendAsync(
        this HttpClient http, HttpMethod method, string path, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Content = body is null ? null : JsonContent.Create(body);
        request.Headers.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
        return await http.SendAsync(request, Ct);
    }

    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    /// <summary>Checks the fields every error response has, and returns the body.</summary>
    public static async Task<JsonElement> AssertProblemAsync(
        this HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.ReadJsonAsync();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        Assert.Equal("about:blank", problem.GetProperty("type").GetString());
        Assert.NotEmpty(problem.GetProperty("title").GetString()!);
        Assert.Matches("^[0-9a-f]{32}$", problem.GetProperty("traceId").GetString());
        return problem;
    }
}
