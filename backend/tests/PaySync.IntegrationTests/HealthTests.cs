using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Npgsql;

namespace PaySync.IntegrationTests;

public class HealthTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Live_returns_200_without_a_database_or_connection_string()
    {
        using var api = await StartAsync(connectionString: null);
        using var http = Client(api);

        var response = await http.GetAsync("/health/live", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(Ct));
        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task Ready_follows_the_database_while_live_stays_up()
    {
        await using var database = await TestDatabase.CreateAsync(Ct);
        // Pooled like production: after the drop, the Api is left with a dead connection.
        var connection = new NpgsqlConnectionStringBuilder(database.AppConnection) { Pooling = true };
        using var api = await StartAsync(connection.ConnectionString);
        using var http = Client(api);

        var ready = await http.GetAsync("/health/ready", Ct);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("Healthy", await ready.Content.ReadAsStringAsync(Ct));

        await database.DisposeAsync();

        await AssertNotReadyAsync(http);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/live", Ct)).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    // Npgsql quotes the unknown keyword in its error, e.g. when a password contains ';'.
    [InlineData("Host=127.0.0.1;Password=top-secret;top-secret-tail=1")]
    [InlineData("top-secret")]
    // Nothing listens on port 1.
    [InlineData("Host=127.0.0.1;Port=1;Database=paysync;Username=paysync_app;Password=top-secret")]
    public async Task Ready_returns_503_without_details_when_the_connection_is_unusable(string? connection)
    {
        using var api = await StartAsync(connection);
        using var http = Client(api);

        await AssertNotReadyAsync(http);

        await AssertLogHasNoSecretAsync(api, "top-secret");
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/live", Ct)).StatusCode);
    }

    [Fact]
    public async Task Ready_does_not_log_a_rejected_password()
    {
        await using var database = await TestDatabase.CreateAsync(Ct);
        var connection = new NpgsqlConnectionStringBuilder(database.AppConnection) { Password = "top-secret" };
        using var api = await StartAsync(connection.ConnectionString);
        using var http = Client(api);

        await AssertNotReadyAsync(http);

        await AssertLogHasNoSecretAsync(api, "top-secret");
        // Proves the server was reached and refused the login.
        Assert.Contains(PostgresErrorCodes.InvalidPassword, api.Output);
    }

    [Fact]
    public async Task Ready_gives_up_quickly_when_the_database_does_not_answer()
    {
        // Accepts connections (through its backlog) but never replies.
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        using var api = await StartAsync($"Host=127.0.0.1;Port={port};Database=paysync;Username=paysync_app;Password=x");
        using var http = Client(api);

        var elapsed = Stopwatch.StartNew();
        await AssertNotReadyAsync(http);

        // The default connect timeout of Npgsql would be 15 s.
        Assert.InRange(elapsed.Elapsed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(8));
    }

    [Fact]
    public async Task Ready_gives_up_quickly_when_the_database_hangs_on_an_open_connection()
    {
        await using var database = await TestDatabase.CreateAsync(Ct);
        var connection = new NpgsqlConnectionStringBuilder(database.AppConnection) { Pooling = true };
        using var proxy = new FreezableProxy(connection.Host!, connection.Port);
        (connection.Host, connection.Port) = ("127.0.0.1", proxy.Port);
        using var api = await StartAsync(connection.ConnectionString);
        using var http = Client(api);
        // Leaves an open connection in the pool, so the next check hangs in its query.
        var checks = await WaitUntilReadyAsync(http);
        // Earlier failures must not pass for the one below.
        await api.WaitForLogAsync("Request finished", checks);
        var earlierLog = api.Output.Length;

        proxy.Freeze();
        var elapsed = Stopwatch.StartNew();
        await AssertNotReadyAsync(http);

        // Npgsql alone needs 6 s here: its query timeout plus two attempts to send a cancel request.
        Assert.InRange(elapsed.Elapsed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
        await api.WaitForLogAsync("with status Unhealthy", checks);
        Assert.Contains($"Database is not reachable ({nameof(TimeoutException)}", api.Output[earlierLog..]);
    }

    [Fact]
    public async Task Ready_logs_no_error_when_the_client_disconnects()
    {
        await using var database = await TestDatabase.CreateAsync(Ct);
        var connection = new NpgsqlConnectionStringBuilder(database.AppConnection) { Pooling = true };
        using var proxy = new FreezableProxy(connection.Host!, connection.Port);
        (connection.Host, connection.Port) = ("127.0.0.1", proxy.Port);
        using var api = await StartAsync(connection.ConnectionString);
        using var http = Client(api);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/ready", Ct)).StatusCode);
        await api.WaitForLogAsync("Request finished");
        var earlierLog = api.Output.Length;

        proxy.Freeze();
        using var disconnect = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var request = http.GetAsync("/health/ready", disconnect.Token);
        // The check is now waiting for the database. Cancelling closes the client's socket.
        await proxy.Stalled.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await disconnect.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);

        // Logged after anything the check, the health check service and Kestrel have to say.
        await api.WaitForLogAsync("Request finished", count: 2);
        var log = api.Output[earlierLog..];
        Assert.DoesNotContain("Database is not reachable", log);
        Assert.Contains("\"LogLevel\":\"Information\"", log);
        Assert.DoesNotContain("\"LogLevel\":\"Warning\"", log);
        Assert.DoesNotContain("\"LogLevel\":\"Error\"", log);
        Assert.DoesNotContain("\"LogLevel\":\"Critical\"", log);
    }

    [Fact]
    public async Task Disposing_the_api_stops_its_process()
    {
        int id;
        using (var api = await StartAsync(connectionString: null))
        {
            id = api.Id;
            using var running = Process.GetProcessById(id);
            Assert.False(running.HasExited);
        }

        Assert.Throws<ArgumentException>(() => Process.GetProcessById(id));
    }

    private static async Task<ApiProcess> StartAsync(string? connectionString)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        return await ApiProcess.StartAsync(connectionString, timeout.Token);
    }

    private static HttpClient Client(ApiProcess api) =>
        new() { BaseAddress = api.BaseAddress, Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>Returns how many checks it took. The first connection can be slow on a busy machine.</summary>
    private static async Task<int> WaitUntilReadyAsync(HttpClient http)
    {
        var waited = Stopwatch.StartNew();
        for (var checks = 1; ; checks++)
        {
            using var response = await http.GetAsync("/health/ready", Ct);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                return checks;
            }

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(15), "The Api did not become ready.");
            await Task.Delay(50, Ct);
        }
    }

    private static async Task AssertNotReadyAsync(HttpClient http)
    {
        var response = await http.GetAsync("/health/ready", Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task AssertLogHasNoSecretAsync(ApiProcess api, string secret)
    {
        // The framework logs this line after the check's own.
        await api.WaitForLogAsync("with status Unhealthy");

        Assert.Contains("Database is not reachable", api.Output);
        Assert.DoesNotContain(secret, api.Output);
    }
}
