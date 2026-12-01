namespace PaySync.IntegrationTests;

/// <summary>A database, an Api that sends its codes to <see cref="Emails"/>, and a client for it.</summary>
public sealed class CodeFixture : IAsyncLifetime
{
    private ApiProcess? _api;

    public AuthDatabase Database { get; } = new();

    public HttpClient Http { get; } = new();

    internal SmtpCatcher Emails { get; } = new();

    internal ApiProcess Api => _api ?? throw new InvalidOperationException("Not initialized.");

    public async ValueTask InitializeAsync()
    {
        await Database.InitializeAsync();
        _api = await ApiClient.StartAsync(Database.AppConnection, settings: ("Smtp__Port", $"{Emails.Port}"));
        Http.BaseAddress = _api.BaseAddress;
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        _api?.Dispose();
        Emails.Dispose();
        await Database.DisposeAsync();
    }

    /// <summary>Moves the codes of a user into the past, so a test does not have to wait.</summary>
    internal Task AgeCodesAsync(Guid userId, string interval) => Database.ExecuteAsync(
        $"""
        UPDATE verification_codes
        SET created_at = created_at - interval '{interval}', expires_at = expires_at - interval '{interval}'
        WHERE user_id = '{userId}'
        """);

    /// <summary>One line per code, oldest first: the failed attempts and the state of the code.</summary>
    internal Task<List<string>> ReadCodesAsync(Guid userId) => Database.QueryAsync(
        $"""
        SELECT failed_attempts || CASE WHEN consumed_at IS NOT NULL THEN ' used'
            WHEN invalidated_at IS NOT NULL THEN ' invalid' ELSE ' current' END
        FROM verification_codes WHERE user_id = '{userId}' ORDER BY created_at
        """);

    /// <summary>A code that is certainly wrong.</summary>
    internal static string Wrong(string code) => code == "000000" ? "000001" : "000000";
}

/// <summary>
/// Classes that share one fixture. They run one after the other, because an Api for each of
/// them at the same time needs too much memory.
/// </summary>
[CollectionDefinition(Name)]
public sealed class CustomerTestGroup : ICollectionFixture<CodeFixture>
{
    public const string Name = "Customers";
}
