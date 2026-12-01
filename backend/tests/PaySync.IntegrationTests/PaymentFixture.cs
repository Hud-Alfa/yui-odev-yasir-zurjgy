using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PaySync.Domain.Customers;
using PaySync.Domain.Payments;
using PaySync.Infrastructure.Identity;
using PaySync.Infrastructure.Payments;
using PaySync.Infrastructure.Persistence;

namespace PaySync.IntegrationTests;

internal sealed record Payer(User User, string Token, Guid AccountId, string AccountNumber);

public sealed class PaymentFixture : IAsyncLifetime
{
    public const string Pin = "482915";
    public const string WrongPin = "591827";

    // Loglarda aranabilsin diye bütün anahtarlar bununla başlar.
    private const string KeyPrefix = "idempotency-marker-";

    private PaymentApi? _api;

    public AuthDatabase Database { get; } = new();

    internal SmtpCatcher Emails { get; } = new();

    internal PaymentApi Api => _api ?? throw new InvalidOperationException("Not initialized.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await Database.InitializeAsync();
        // Havuz, en kalabalık yarışta da sunucunun bağlantı sınırının altında kalır.
        var connection = new NpgsqlConnectionStringBuilder(Database.AppConnection)
        {
            Pooling = true,
            MaxPoolSize = 25,
            Timeout = 60,
        };
        _api = await PaymentApi.StartAsync(connection.ConnectionString, ("Smtp:Port", $"{Emails.Port}"));
    }

    public async ValueTask DisposeAsync()
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        Emails.Dispose();
        await Database.DisposeAsync();
    }

    internal static string NewKey() => $"{KeyPrefix}{Guid.NewGuid():N}";

    // Başlangıç bakiyesi gerçek yüklemedir; yoksa mutabakat bakiyeyi deftere bağlayamaz.
    internal async Task<Payer> AddPayerAsync(decimal balance = 0)
    {
        var user = await Database.AddCustomerAsync(CustomerStatus.Active);
        await Database.SetPinAsync(user, Pin);
        var accountId = await Database.AddAccountAsync(user);
        var number = await Database.QueryAsync($"SELECT account_number FROM accounts WHERE id = '{accountId}'");
        var payer = new Payer(user, await Database.AddTokenAsync(user), accountId, number.Single());
        if (balance > 0)
        {
            Assert.Equal(HttpStatusCode.Created, (await DepositAsync(payer, balance.ToString(CultureInfo.InvariantCulture))).StatusCode);
        }

        return payer;
    }

    internal Task<HttpResponseMessage> DepositAsync(
        Payer payer,
        string amount,
        string? key = null,
        HttpClient? http = null,
        CancellationTokenSource? disconnect = null) => SendDepositAsync(
        http ?? Api.Http, payer, new { amount, currency = "TRY" }, [key ?? NewKey()], disconnect);

    internal static async Task<HttpResponseMessage> SendDepositAsync(
        HttpClient http, Payer payer, object body, string[] keys, CancellationTokenSource? disconnect = null)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            Ct, disconnect?.Token ?? CancellationToken.None);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/accounts/{payer.AccountId}/deposits");
        request.Content = JsonContent.Create(body);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", payer.Token);
        foreach (var key in keys)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        }

        return await http.SendAsync(request, linked.Token);
    }

    /// <summary>Alıcı yoksa çekme hazırlar.</summary>
    internal async Task<JsonElement> PrepareAsync(Payer payer, string amount, Payer? recipient = null)
    {
        var response = recipient is null
            ? await Api.Http.SendAsync(HttpMethod.Post, "/api/v1/withdrawals/authorizations", payer.Token, new
            {
                sourceAccountId = payer.AccountId,
                amount,
                currency = "TRY",
            })
            : await Api.Http.SendAsync(HttpMethod.Post, "/api/v1/transfers/authorizations", payer.Token, new
            {
                sourceAccountId = payer.AccountId,
                destinationAccountNumber = recipient.AccountNumber,
                amount,
                currency = "TRY",
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadJsonAsync();
    }

    internal async Task<HttpResponseMessage> ConfirmAsync(
        Payer payer,
        JsonElement authorization,
        string pin = Pin,
        string? detailsHash = null,
        HttpClient? http = null,
        CancellationTokenSource? disconnect = null)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            Ct, disconnect?.Token ?? CancellationToken.None);
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"/api/v1/payment-authorizations/{authorization.GetProperty("id")}/confirm");
        request.Content = JsonContent.Create(
            new { pin, detailsHash = detailsHash ?? authorization.GetProperty("detailsHash").GetString() });
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", payer.Token);
        return await (http ?? Api.Http).SendAsync(request, linked.Token);
    }

    // TX1'in bıraktığı durumu hazırlar; spoiled, bir alanını bozar.
    internal async Task<Guid> AddPendingAsync(
        TransactionType type,
        Guid userId,
        Guid? sourceId,
        Guid? destinationId,
        decimal amount,
        string? spoiled = null,
        Guid? authorizationUserId = null,
        TimeSpan age = default)
    {
        var now = TimeProvider.System.GetDatabaseNow() - age;
        var hash = PaymentHash.Compute(type, userId, sourceId, destinationId, amount, "TRY", null);
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaySyncDbContext>();
        PaymentAuthorization? authorization = null;
        if (type != TransactionType.Deposit)
        {
            authorization = new PaymentAuthorization
            {
                Id = Guid.CreateVersion7(),
                UserId = authorizationUserId ?? userId,
                Type = type,
                SourceAccountId = sourceId!.Value,
                DestinationAccountId = destinationId,
                RecipientMaskedName = destinationId is null ? null : "A*** Y***",
                Amount = amount,
                Currency = "TRY",
                DetailsHash = spoiled == "details hash" ? new byte[32] : hash,
                CreatedAt = now,
                ExpiresAt = now.AddMinutes(5),
            };
            if (spoiled != "not consumed")
            {
                authorization.Consume(now);
            }

            db.PaymentAuthorizations.Add(authorization);
        }

        var transaction = new Transaction
        {
            Id = Guid.CreateVersion7(),
            ReferenceNumber = ReferenceNumber.Create(now),
            Type = type,
            InitiatedByUserId = userId,
            AuthorizationId = authorization?.Id,
            IdempotencyKey = authorization is null ? NewKey() : null,
            RequestHash = spoiled == "request hash" ? new byte[32] : hash,
            SourceAccountId = sourceId,
            DestinationAccountId = destinationId,
            Amount = amount,
            Currency = "TRY",
            CreatedAt = now,
        };
        db.Transactions.Add(transaction);
        await db.SaveChangesAsync(Ct);
        return transaction.Id;
    }

    /// <summary>"bakiye sürüm"</summary>
    internal async Task<string> ReadAccountAsync(Payer payer) => Assert.Single(await Database.QueryAsync(
        $"SELECT concat_ws(' ', balance, version) FROM accounts WHERE id = '{payer.AccountId}'"));

    /// <summary>Kullanıcının işlemleri: "tür durum hata defter-satırı-sayısı"</summary>
    internal Task<List<string>> ReadTransactionsAsync(Payer payer) => Database.QueryAsync(
        $"""
        SELECT concat_ws(' ', type, status, error_code,
            (SELECT count(*) FROM ledger_entries e WHERE e.transaction_id = t.id))
        FROM transactions t WHERE initiated_by_user_id = '{payer.User.Id}' ORDER BY id
        """);

    /// <summary>"PIN-hatası-sayısı used|unused"</summary>
    internal async Task<string> ReadAuthorizationAsync(JsonElement authorization) =>
        Assert.Single(await Database.QueryAsync(
            $"""
            SELECT p.failed_attempts || CASE WHEN a.consumed_at IS NULL THEN ' unused' ELSE ' used' END
            FROM payment_authorizations a JOIN pin_credentials p ON p.user_id = a.user_id
            WHERE a.id = '{authorization.GetProperty("id")}'
            """));

    // Trigger'ın her çağrısında sıradaki sayıyla (n) çalışır. nextval geri alınmaz, bu yüzden tekrarlar da sayılır.
    internal Task AddTriggerAsync(string trigger, string statement) => Database.ExecuteAsync(
        $"""
        CREATE SEQUENCE test_fault_calls;
        CREATE FUNCTION test_fault() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER AS $$
        DECLARE
            n bigint := nextval('public.test_fault_calls');
        BEGIN
            {statement};
            RETURN NEW;
        END
        $$;
        CREATE {trigger} FOR EACH ROW EXECUTE FUNCTION test_fault();
        """);

    internal Task RemoveTriggerAsync() => Database.ExecuteAsync(
        "DROP FUNCTION IF EXISTS test_fault CASCADE; DROP SEQUENCE IF EXISTS test_fault_calls");

    // Diğer testlerin veritabanları sayılmaz. pg_locks'ta satır beklemelerinin veritabanı boştur, süreçten bulunur.
    internal async Task WaitForBlockedAsync(int min, int max = int.MaxValue)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (await Database.QueryAsync(
            """
            SELECT count(DISTINCT l.pid)::int FROM pg_locks l JOIN pg_stat_activity a ON a.pid = l.pid
            WHERE NOT l.granted AND a.datname = current_database()
            """) is not [var found] || int.Parse(found, CultureInfo.InvariantCulture) is var count
            && (count < min || count > max))
        {
            Assert.True(DateTime.UtcNow < deadline, "The sessions do not wait for the locks as expected.");
            await Task.Delay(50, Ct);
        }
    }

    // E11: bütün defter, hesaplar ve işlemler birbirini tutar.
    internal async Task ReconcileAsync() => Assert.Empty(await Database.QueryAsync(
        """
        SELECT 'transaction ' || t.id FROM transactions t LEFT JOIN ledger_entries e ON e.transaction_id = t.id
        GROUP BY t.id
        HAVING count(e.id) <> CASE t.status WHEN 'Succeeded' THEN 2 ELSE 0 END
            OR sum(e.amount) FILTER (WHERE e.direction = 'Debit') <> t.amount
            OR sum(e.amount) FILTER (WHERE e.direction = 'Credit') <> t.amount
        UNION ALL
        SELECT 'account ' || a.id FROM accounts a LEFT JOIN ledger_entries e ON e.account_id = a.id
        WHERE a.kind = 'Customer'
        GROUP BY a.id
        HAVING a.balance <> coalesce(sum(CASE e.direction WHEN 'Credit' THEN e.amount ELSE -e.amount END), 0)
            OR a.version <> count(e.id)
        UNION ALL
        SELECT 'entry ' || id FROM (
            SELECT id, posted_at, balance_after, account_version,
                sum(CASE direction WHEN 'Credit' THEN amount ELSE -amount END) OVER account AS balance,
                row_number() OVER account AS version,
                lag(posted_at) OVER account AS previous
            FROM ledger_entries WHERE account_version IS NOT NULL
            WINDOW account AS (PARTITION BY account_id ORDER BY account_version)) entries
        WHERE balance_after <> balance OR account_version <> version OR posted_at < previous
        UNION ALL
        SELECT 'ledger' FROM ledger_entries
        HAVING sum(CASE direction WHEN 'Credit' THEN amount ELSE -amount END) <> 0
        """));

    internal static void AssertLogHasNoSecrets(string log)
    {
        // Rastgele bir kimliğin içindeki aynı rakamlar sayılmaz.
        Assert.DoesNotMatch($"(?<![0-9a-f])({Pin}|{WrongPin})(?![0-9a-f])", log);
        Assert.DoesNotContain(KeyPrefix, log);
        Assert.DoesNotContain(TestKeys.Pin, log);
        Assert.DoesNotContain("eyJ", log);
    }
}

public abstract class PaymentTest(PaymentFixture fixture) : IAsyncLifetime
{
    private protected PaymentFixture Fixture => fixture;

    private protected AuthDatabase Db => fixture.Database;

    private protected PaymentApi Api => fixture.Api;

    private protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public virtual ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public virtual async ValueTask DisposeAsync()
    {
        Api.Clock.Offset = TimeSpan.Zero;
        Api.Faults.Reset();
        await fixture.RemoveTriggerAsync();
        await fixture.ReconcileAsync();
        PaymentFixture.AssertLogHasNoSecrets(Api.Log.Output);
        GC.SuppressFinalize(this);
    }
}
