using System.Buffers.Binary;
using System.Buffers.Text;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PaySync.Application.Payments;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Payments;
using PaySync.Infrastructure.Persistence;

namespace PaySync.IntegrationTests;

public sealed class HistoryTests(PaymentFixture fixture) : PaymentTest(fixture), IClassFixture<PaymentFixture>
{
    private const string Start = "2026-01-10T10:00:00";
    private const string DefaultOrder = "e f g d c a b h";

    // Cursor'ın bayt düzeni; bilerek koddan alınmaz.
    private const int CursorSize = 57;
    private const int ValueStart = 33;
    private const int IdStart = 41;

    // Adlar açıklamadadır. Aynı zamanlı ve aynı tutarlı satırların sırasını yalnızca id belirler.
    private static readonly (string Name, int Id, string Type, string Time, string Amount)[] s_rows =
    [
        ("a", 5, "Withdrawal", $"{Start}.000000Z", "10.00"),
        ("b", 2, "Deposit", $"{Start}.000000Z", "10.00"),
        ("c", 8, "Withdrawal", $"{Start}.000000Z", "20.00"),
        ("d", 1, "Deposit", $"{Start}.000001Z", "10.00"),
        ("e", 7, "Withdrawal", $"{Start}.000002Z", "5.00"),
        ("f", 3, "Deposit", $"{Start}.000002Z", "20.00"),
        ("g", 4, "Transfer", $"{Start}.000001Z", "9.99"),
        ("h", 6, "Deposit", "2026-01-10T09:59:59.999999Z", "10.00"),
    ];

    private static readonly HistoryFilter s_noFilter = new(null, null, null, null, null, false, false);

    [Theory]
    [InlineData(null, DefaultOrder)]
    [InlineData("-createdAt", DefaultOrder)]
    [InlineData("createdAt", "h b a c d g f e")]
    [InlineData("-amount", "c f h a b d g e")]
    [InlineData("amount", "e g d b a h f c")]
    public async Task Pages_have_every_row_once_in_the_sort_order(string? sort, string expected)
    {
        var payer = await AddHistoryAsync();
        var query = sort is null ? "" : $"&sort={sort}";

        // Sondaki sayfa her dizide tam doludur. Sınır sayfalar arasında değişir.
        foreach (var limits in new int[][] { [8], [4, 4], [3, 1, 2, 2], [1, 1, 1, 1, 1, 1, 1, 1] })
        {
            var names = new List<string>();
            string? cursor = null;
            foreach (var limit in limits)
            {
                var page = await ListAsync(payer, $"limit={limit}{query}{(cursor is null ? "" : $"&cursor={cursor}")}");
                Assert.Equal(limit, page.GetProperty("items").GetArrayLength());
                names.Add(Names(page));
                cursor = page.TryGetProperty("nextCursor", out var next) ? next.GetString() : null;
                Assert.Equal(names.Count < limits.Length, cursor is not null);
            }

            Assert.Equal(expected, string.Join(' ', names));
        }
    }

    [Fact]
    public async Task Row_added_between_pages_is_seen_only_ahead_of_the_cursor()
    {
        var payer = await AddHistoryAsync();
        var first = await ListAsync(payer, "limit=3");
        Assert.Equal("e f g", Names(first));

        await AddAsync("Deposit", "Pending", payer, payer.AccountId, "1", $"{Start}.000005Z", "x");
        await AddAsync("Deposit", "Pending", payer, payer.AccountId, "1", "2026-01-10T09:59:59.999999Z", "y", lastId: 9);

        var second = await ListAsync(payer, $"limit=100&cursor={first.GetProperty("nextCursor")}");
        Assert.Equal("d c a b y h", Names(second));
        Assert.Equal("x e f g d c a b y h", Names(await ListAsync(payer, "")));
    }

    [Theory]
    [InlineData($"from={Start}Z", "e f g d c a b")]
    [InlineData($"to={Start}Z", "h")]
    [InlineData($"from={Start}.000001Z&to={Start}.000002Z", "g d")]
    [InlineData("from=2026-01-10T13:00:00.000001%2B03:00&to=2026-01-10T04:30:00.000002-05:30", "g d")]
    [InlineData($"from={Start}Z&to={Start}Z", "")]
    [InlineData("minAmount=10", "f d c a b h")]
    [InlineData("maxAmount=10.0", "e g d a b h")]
    [InlineData("minAmount=10&maxAmount=10.00", "d a b h")]
    [InlineData("type=Deposit", "f d b h")]
    [InlineData($"type=Withdrawal&from={Start}Z&to={Start}.000002Z&minAmount=10&maxAmount=10&sort=amount", "a")]
    [InlineData("minAmount=99999999999999999.99", "")]
    [InlineData("from=0001-01-01T00:00:00Z&to=9999-12-31T23:59:59.999999Z&minAmount=0", DefaultOrder)]
    public async Task Filters_can_be_combined(string query, string expected)
    {
        var page = await ListAsync(await AddHistoryAsync(), query);

        Assert.Equal(expected, Names(page));
        Assert.False(page.TryGetProperty("nextCursor", out _));
    }

    [Theory]
    [InlineData("from=2026-01-10", "from")]
    [InlineData("from=2026-01-10T10:00:00", "from")]
    [InlineData("from=2026-01-10T10:00:00+03:00", "from")]
    [InlineData("from=2026-01-10T10:00:00.0000001Z", "from")]
    [InlineData("from=2026-02-30T10:00:00Z", "from")]
    [InlineData("from=0001-01-01T00:00:00%2B03:00", "from")]
    [InlineData("to=9999-12-31T23:59:59-03:00", "to")]
    [InlineData("to=2026-01-10T10:00:00%2B99:99", "to")]
    [InlineData("from=2026-01-10T10:00:00Z&to=2026-01-10T12:59:59%2B03:00", "to")]
    [InlineData("from=2026-01-10T10:00:00Z&from=2026-01-11T10:00:00Z", "from")]
    [InlineData("from=", "from")]
    [InlineData("type=Refund", "type")]
    [InlineData("type=1", "type")]
    [InlineData("type=999999999999", "type")]
    [InlineData("type=Deposit,Transfer", "type")]
    [InlineData("type=", "type")]
    [InlineData("minAmount=-1", "minAmount")]
    [InlineData("minAmount=1.001", "minAmount")]
    [InlineData("minAmount=1e3", "minAmount")]
    [InlineData("maxAmount=100000000000000000", "maxAmount")]
    [InlineData("minAmount=10.01&maxAmount=10", "maxAmount")]
    [InlineData("minAmount=1&minAmount=2", "minAmount")]
    [InlineData("maxAmount=%20", "maxAmount")]
    [InlineData("sort=id", "sort")]
    [InlineData("sort=createdat", "sort")]
    [InlineData("sort=amount,id", "sort")]
    [InlineData("sort=amount&sort=-amount", "sort")]
    [InlineData("limit=0", "limit")]
    [InlineData("limit=101", "limit")]
    [InlineData("limit=99999999999", "limit")]
    [InlineData("limit=1&LIMIT=2", "limit")]
    public async Task Invalid_filter_is_rejected(string query, string field)
    {
        var payer = await Fixture.AddPayerAsync();

        var problem = await (await GetAsync(payer.Token, $"accounts/{payer.AccountId}/transactions?{query}"))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        Assert.Equal(field, Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
    }

    [Fact]
    public async Task Damaged_cursor_is_rejected()
    {
        var payer = await AddHistoryAsync();
        var byTime = await ReadCursorAsync(payer, "limit=1");
        var byAmount = await ReadCursorAsync(payer, "limit=1&sort=amount");
        Assert.Equal(CursorSize, Base64Url.DecodeFromChars(byTime).Length);
        string[] damaged =
        [
            "", "%20", "x", "%00", new string('A', 76), new string('A', 4000),
            byTime[..^1], byTime[..^4], byTime + "A", byTime + "AAAA", $"{byTime}=", $"{byTime[..^1]}=",
            $"{byTime[..^1]}%20", $"%20{byTime}", $"%C5%9F{byTime[1..]}", $"{byTime[..^1]}%2B",
            $"{byTime}&cursor={byTime}",
            Change(byTime, bytes => bytes[0] = 0),
            Change(byTime, bytes => bytes[0] = 2),
            Change(byTime, bytes => bytes[1] ^= 1),
            Change(byTime, bytes => WriteValue(bytes, ulong.MaxValue)),
            Change(byTime, bytes => WriteValue(bytes, 1UL << 63)),
            // .NET'in son anından bir mikrosaniye sonrası.
            Change(byTime, bytes => WriteValue(bytes, 3_155_378_976_000_000_000)),
            // PostgreSQL mikrosaniyeden küçük zaman tutmaz.
            Change(byTime, bytes => WriteValue(bytes, 10_001)),
        ];
        foreach (var cursor in damaged)
        {
            await AssertInvalidAsync($"cursor={cursor}");
        }

        foreach (var value in new[] { 0UL, 10_000_000_000_000_000_000UL, ulong.MaxValue })
        {
            await AssertInvalidAsync($"sort=amount&cursor={Change(byAmount, bytes => WriteValue(bytes, value))}");
        }

        // Aralığın uçları da çalışır.
        Assert.Equal("", Names(await ListAsync(payer, $"cursor={Change(byTime, b => WriteValue(b, 0))}")));
        Assert.Equal(DefaultOrder, Names(await ListAsync(
            payer, $"cursor={Change(byTime, b => WriteValue(b, 3_155_378_975_999_999_990))}")));
        Assert.Equal("", Names(await ListAsync(
            payer, $"sort=amount&cursor={Change(byAmount, b => WriteValue(b, 9_999_999_999_999_999_999))}")));

        async Task AssertInvalidAsync(string query) => await (await GetAsync(
                payer.Token, $"accounts/{payer.AccountId}/transactions?{query}"))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "INVALID_CURSOR");
    }

    [Fact]
    public async Task Cursor_belongs_to_its_account_filter_and_sort()
    {
        const string query = $"from={Start}Z&to=2026-01-11T00:00:00Z&minAmount=10&maxAmount=20&type=Deposit";
        var payer = await AddHistoryAsync();
        var second = payer with { AccountId = await Db.AddAccountAsync(payer.User) };
        var cursor = await ReadCursorAsync(payer, $"{query}&limit=1");

        foreach (var same in new[]
        {
            query,
            $"{query}&limit=50&sort=-createdAt",
            "type=deposit&maxAmount=20.00&minAmount=10.0&from=2026-01-10T13:00:00.0%2B03:00"
            + "&to=2026-01-10T19:00:00-05:00",
        })
        {
            Assert.Equal("d b", Names(await ListAsync(payer, $"{same}&cursor={cursor}")));
        }

        await AssertInvalidAsync(second, query);
        await AssertInvalidAsync(payer, $"{query}&sort=createdAt");
        await AssertInvalidAsync(payer, $"{query}&sort=-amount");
        foreach (var (old, changed) in new[]
        {
            ($"from={Start}Z", $"from={Start}.000001Z"),
            ("to=2026-01-11T00:00:00Z&", ""),
            ("to=2026-01-11T00:00:00Z", "to=2026-01-12T00:00:00Z"),
            ("minAmount=10", "minAmount=10.01"),
            ("maxAmount=20", "maxAmount=21"),
            ("&type=Deposit", "&type=Transfer"),
            ("&type=Deposit", ""),
        })
        {
            Assert.Contains(old, query);
            await AssertInvalidAsync(payer, query.Replace(old, changed));
        }

        async Task AssertInvalidAsync(Payer caller, string other) => await (await GetAsync(
                caller.Token, $"accounts/{caller.AccountId}/transactions?{other}&cursor={cursor}"))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "INVALID_CURSOR");
    }

    [Fact]
    public async Task Forged_cursor_gives_no_more_access()
    {
        var sender = await AddHistoryAsync();
        var recipient = await Fixture.AddPayerAsync();
        await AddAsync("Transfer", "Pending", sender, sender.AccountId, "1", $"{Start}Z", "hidden", recipient.AccountId);
        await AddAsync("Transfer", "Failed", sender, sender.AccountId, "1", $"{Start}Z", "hidden", recipient.AccountId);
        await AddAsync("Deposit", "Pending", recipient, recipient.AccountId, "1", $"{Start}Z", "own");
        await AddAsync("Deposit", "Pending", recipient, recipient.AccountId, "1", "2026-01-09T00:00:00Z", "older");
        var cursor = await ReadCursorAsync(recipient, "limit=1");

        var latest = Change(cursor, bytes =>
        {
            WriteValue(bytes, 3_155_378_975_999_999_990);
            bytes.AsSpan(IdStart).Fill(0xFF);
        });
        Assert.Equal("own older", Names(await ListAsync(recipient, $"cursor={latest}")));

        // Bağlamı başkasının hesabıyla yeniden hesaplanmış cursor.
        await using var scope = Api.Services.CreateAsyncScope();
        var transaction = await scope.ServiceProvider.GetRequiredService<PaySyncDbContext>().Transactions
            .FirstAsync(t => t.DestinationAccountId == recipient.AccountId, Ct);
        foreach (var accountId in new[] { sender.AccountId, Guid.Parse(MigratedDatabase.SystemAccountId) })
        {
            var forged = HistoryCursor.Encode(transaction, accountId, s_noFilter);
            await (await GetAsync(recipient.Token, $"accounts/{accountId}/transactions?cursor={forged}"))
                .AssertProblemAsync(HttpStatusCode.NotFound, "NOT_FOUND");
            await (await GetAsync(recipient.Token, $"accounts/{accountId}/transactions?cursor=x"))
                .AssertProblemAsync(HttpStatusCode.NotFound, "NOT_FOUND");
        }
    }

    [Theory]
    [InlineData("Succeeded", 100)]
    [InlineData("Failed", 10)]
    [InlineData("Pending", 100)]
    public async Task Transfer_is_shown_by_side_and_status(string status, int balance)
    {
        var sender = await Fixture.AddPayerAsync(balance);
        var recipient = await Fixture.AddPayerAsync(5);
        var stranger = await Fixture.AddPayerAsync();
        var admin = await Db.AddTokenAsync(await Db.AddAdminAsync());
        var succeeded = status == "Succeeded";
        const string senderName = "A*** Y***";
        const string recipientName = "C*** K***";
        await RenameAsync("Can", "Kaya");
        var reference = await AddTransferAsync();
        // Onaylanan ad kalır.
        await RenameAsync("Eve", "Eren");

        foreach (var customerStatus in new[] { "Active", "Suspended" })
        {
            await Db.ExecuteAsync(
                $"""
                UPDATE customers SET status = '{customerStatus}'
                WHERE id IN ('{sender.User.CustomerId}', '{recipient.User.CustomerId}', '{stranger.User.CustomerId}')
                """);

            var seenBySender = $"{Full(sender, "source")},{Masked(recipient, "destination", recipientName)}";
            await AssertListAsync(sender.Token, sender, Item("Debit", "70.00", seenBySender));
            await AssertDetailAsync(sender.Token, Detail(seenBySender));

            var seenByRecipient = $"{Masked(sender, "source", senderName)},{Full(recipient, "destination")}";
            await AssertListAsync(
                recipient.Token, recipient, succeeded ? Item("Credit", "35.00", seenByRecipient) : null);
            await AssertDetailAsync(recipient.Token, succeeded ? Detail(seenByRecipient) : null);

            var seenByAdmin =
                $"{Masked(sender, "source", senderName)},{Masked(recipient, "destination", recipientName)}";
            await AssertListAsync(admin, sender, Item("Debit", "70.00", seenByAdmin));
            await AssertListAsync(admin, recipient, Item("Credit", "35.00", seenByAdmin));
            await AssertDetailAsync(admin, Detail(seenByAdmin));

            await AssertDetailAsync(stranger.Token, null);
            foreach (var (token, account) in new[]
            {
                (stranger.Token, sender.AccountId), (recipient.Token, sender.AccountId),
                (sender.Token, recipient.AccountId),
            })
            {
                await AssertNotFoundAsync(token, $"accounts/{account}/transactions");
            }
        }

        async Task<string> AddTransferAsync()
        {
            if (status == "Pending")
            {
                return await AddAsync(
                    "Transfer", status, sender, sender.AccountId, "30", $"{Start}Z", "Rent", recipient.AccountId,
                    recipientName);
            }

            var prepared = await Api.Http.SendAsync(
                HttpMethod.Post, "/api/v1/transfers/authorizations", sender.Token, new
                {
                    sourceAccountId = sender.AccountId,
                    destinationAccountNumber = recipient.AccountNumber,
                    amount = "30",
                    currency = "TRY",
                    description = "Rent",
                });
            var confirmed = await Fixture.ConfirmAsync(sender, await prepared.ReadJsonAsync());
            if (!succeeded)
            {
                return (await confirmed.AssertProblemAsync(
                        HttpStatusCode.UnprocessableEntity, "INSUFFICIENT_FUNDS"))
                    .GetProperty("transactionReference").GetString()!;
            }

            // Cevaptaki adres, aynı içeriği verir.
            var read = await Api.Http.SendAsync(HttpMethod.Get, $"{confirmed.Headers.Location}", sender.Token);
            Assert.Equal(await confirmed.Content.ReadAsStringAsync(Ct), await read.Content.ReadAsStringAsync(Ct));
            return (await read.ReadJsonAsync()).GetProperty("reference").GetString()!;
        }

        Task RenameAsync(string first, string last) => Db.ExecuteAsync(
            $"""
            UPDATE customers SET first_name = '{first}', last_name = '{last}' WHERE id = '{recipient.User.CustomerId}'
            """);

        async Task AssertListAsync(string token, Payer account, string? expected) => Assert.Equal(
            expected is null ? [] : [expected],
            (await ListAsync(account with { Token = token }, "type=Transfer"))
                .GetProperty("items").EnumerateArray().Select(Describe));

        async Task AssertDetailAsync(string token, string? expected)
        {
            if (expected is null)
            {
                await AssertNotFoundAsync(token, $"transactions/{reference}");
                return;
            }

            Assert.Equal(expected, Describe(await ReadAsync(token, $"transactions/{reference}")));
        }

        string Item(string direction, string balanceAfter, string accounts) => Json(
            $"\"direction\":\"{direction}\",",
            succeeded ? $"\"balanceAfter\":\"{balanceAfter}\"," : "",
            accounts);

        string Detail(string accounts) => Json("", "", accounts);

        string Json(string direction, string balanceAfter, string accounts) =>
            $"{{\"reference\":\"{reference}\",\"type\":\"Transfer\",\"status\":\"{status}\",{direction}"
            + $"\"amount\":\"30.00\",\"currency\":\"TRY\",\"createdAt\":\"*\",{balanceAfter}"
            + $"\"description\":\"Rent\",{accounts}{(status == "Pending" ? "" : ",\"completedAt\":\"*\"")}}}";
    }

    [Theory]
    [InlineData("Deposit", "Succeeded")]
    [InlineData("Deposit", "Failed")]
    [InlineData("Deposit", "Pending")]
    [InlineData("Withdrawal", "Succeeded")]
    [InlineData("Withdrawal", "Failed")]
    [InlineData("Withdrawal", "Pending")]
    public async Task Deposit_and_withdrawal_are_for_the_owner_and_admins(string type, string status)
    {
        // Bu yükleme listede ayrı görünmesin diye tarih filtresinin dışında kalır.
        var payer = await Fixture.AddPayerAsync(100);
        var other = await Fixture.AddPayerAsync();
        var admin = await Db.AddTokenAsync(await Db.AddAdminAsync());
        var from = (await Db.QueryAsync("SELECT to_char(now() AT TIME ZONE 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS.US\"Z\"')"))
            .Single();
        var query = status == "Succeeded" ? $"type={type}&from={from}" : $"type={type}&to=2026-01-11T00:00:00Z";
        var reference = status != "Succeeded"
            ? await AddAsync(type, status, payer, payer.AccountId, "30", $"{Start}Z", null)
            : (await (type == "Deposit"
                    ? await Fixture.DepositAsync(payer, "30")
                    : await Fixture.ConfirmAsync(payer, await Fixture.PrepareAsync(payer, "30")))
                .ReadJsonAsync()).GetProperty("reference").GetString();
        var (direction, side, balance) = type == "Deposit"
            ? ("Credit", "destination", "130.00")
            : ("Debit", "source", "70.00");

        foreach (var (token, account) in new[]
        {
            (payer.Token, Full(payer, side)), (admin, Masked(payer, side, "A*** Y***")),
        })
        {
            Assert.Equal(
                Json($"\"direction\":\"{direction}\",", $"\"balanceAfter\":\"{balance}\",", account),
                Describe(Assert.Single(
                    (await ListAsync(payer with { Token = token }, query)).GetProperty("items").EnumerateArray())));
            Assert.Equal(Json("", "", account), Describe(await ReadAsync(token, $"transactions/{reference}")));
        }

        await AssertNotFoundAsync(other.Token, $"transactions/{reference}");

        string Json(string directionField, string balanceAfter, string account) =>
            $"{{\"reference\":\"{reference}\",\"type\":\"{type}\",\"status\":\"{status}\",{directionField}"
            + "\"amount\":\"30.00\",\"currency\":\"TRY\",\"createdAt\":\"*\","
            + $"{(status == "Succeeded" ? balanceAfter : "")}{account}"
            + $"{(status == "Pending" ? "" : ",\"completedAt\":\"*\"")}}}";
    }

    [Fact]
    public async Task Transfer_between_own_accounts_is_once_in_each_list()
    {
        var source = await Fixture.AddPayerAsync(100);
        var accountId = await Db.AddAccountAsync(source.User);
        var destination = source with
        {
            AccountId = accountId,
            AccountNumber = (await Db.QueryAsync($"SELECT account_number FROM accounts WHERE id = '{accountId}'")).Single(),
        };
        var confirmed = await Fixture.ConfirmAsync(source, await Fixture.PrepareAsync(source, "40", destination));
        Assert.Equal(HttpStatusCode.Created, confirmed.StatusCode);
        var pending = await AddAsync(
            "Transfer", "Pending", source, source.AccountId, "1", $"{Start}Z", "pending", destination.AccountId);
        var failed = await AddAsync(
            "Transfer", "Failed", source, source.AccountId, "1", $"{Start}Z", "failed", destination.AccountId);

        var outgoing = (await ListAsync(source, "type=Transfer")).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(3, outgoing.Count);
        AssertSucceeded(outgoing[0], "Debit", "60.00");
        Assert.All(outgoing[1..], item => Assert.Equal("Debit", item.GetProperty("direction").GetString()));

        AssertSucceeded(
            Assert.Single((await ListAsync(destination, "")).GetProperty("items").EnumerateArray()), "Credit", "40.00");
        foreach (var reference in new[] { pending, failed })
        {
            Assert.Equal(
                reference,
                (await ReadAsync(source.Token, $"transactions/{reference}")).GetProperty("reference").GetString());
        }

        void AssertSucceeded(JsonElement item, string direction, string balance)
        {
            Assert.Equal("Succeeded", item.GetProperty("status").GetString());
            Assert.Equal(direction, item.GetProperty("direction").GetString());
            Assert.Equal(balance, item.GetProperty("balanceAfter").GetString());
            Assert.EndsWith(
                $"{Full(source, "source")},{Full(destination, "destination")},\"completedAt\":\"*\"}}", Describe(item));
        }
    }

    // Uygulama böyle satır yazmaz, ama okuma da sistem hesabını veya başkasının yüklemesini açmamalı.
    [Fact]
    public async Task Broken_rows_do_not_show_the_system_account_or_the_deposit_of_another_user()
    {
        var payer = await Fixture.AddPayerAsync();
        var other = await Fixture.AddPayerAsync();
        var admin = await Db.AddTokenAsync(await Db.AddAdminAsync());
        var system = Guid.Parse(MigratedDatabase.SystemAccountId);
        var reference = await AddAsync(
            "Transfer", "Pending", payer, payer.AccountId, "1", $"{Start}Z", "system", system);
        var deposit = await AddAsync("Deposit", "Pending", other, payer.AccountId, "1", $"{Start}Z", "deposit");

        foreach (var token in new[] { payer.Token, admin })
        {
            var detail = await ReadAsync(token, $"transactions/{reference}");
            Assert.True(detail.TryGetProperty("sourceAccount", out _));
            Assert.False(detail.TryGetProperty("destinationAccount", out _));
            var item = Assert.Single((await ListAsync(payer with { Token = token }, "type=Transfer"))
                .GetProperty("items").EnumerateArray());
            Assert.False(item.TryGetProperty("destinationAccount", out _));
            await AssertNotFoundAsync(token, $"accounts/{system}/transactions");
        }

        Assert.Empty((await ListAsync(payer, "type=Deposit")).GetProperty("items").EnumerateArray());
        await AssertNotFoundAsync(payer.Token, $"transactions/{deposit}");
    }

    [Theory]
    [InlineData("TRX-20260110-000000000000")]
    [InlineData("TRX-20260110-00000000000I")]
    [InlineData("trx-20260110-000000000000")]
    [InlineData("TRX-20260110-000000000000%0A")]
    [InlineData("x")]
    public async Task Unknown_or_malformed_reference_is_not_found(string reference)
    {
        var admin = await Db.AddTokenAsync(await Db.AddAdminAsync());

        await AssertNotFoundAsync(admin, $"transactions/{reference}");
        await (await GetAsync(null, $"transactions/{reference}"))
            .AssertProblemAsync(HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
    }

    // EF sürümü değişse de kolların sırası ve sınırı kalmalı, yoksa yoğun hesabın bütün satırları okunur.
    [Theory]
    [InlineData("sort=-createdAt")]
    [InlineData("sort=amount")]
    public async Task Page_is_one_query_that_limits_both_sides(string query)
    {
        var payer = await AddHistoryAsync();
        var cursor = await ReadCursorAsync(payer, $"{query}&limit=1");
        var commands = new List<string>();
        Api.Faults.Executing = command =>
        {
            commands.Add(command);
            return Task.CompletedTask;
        };

        await ListAsync(payer, $"{query}&cursor={cursor}");

        var page = Assert.Single(commands, c => c.Contains("transactions", StringComparison.Ordinal));
        Assert.Single(commands, c => c.Contains("ledger_entries", StringComparison.Ordinal));
        Assert.Single(commands, c => c.Contains("customers", StringComparison.Ordinal)
            && c.Contains("accounts", StringComparison.Ordinal));
        var sides = page.Split("UNION ALL");
        Assert.Equal(2, sides.Length);
        Assert.All(sides, side => Assert.Matches(@"\) [<>] \(@[\s\S]*ORDER BY[\s\S]*LIMIT @", side));
        Assert.Equal(3, page.Split("LIMIT @").Length - 1);
        Assert.DoesNotContain("OFFSET", page);
        Assert.DoesNotContain(commands, c => c.Contains("FOR UPDATE", StringComparison.Ordinal)
            || c.Contains("FOR SHARE", StringComparison.Ordinal) || c.Contains("INSERT", StringComparison.Ordinal)
            || c.Contains("UPDATE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Log_has_no_query_string_name_or_description()
    {
        var payer = await AddHistoryAsync();
        await Db.ExecuteAsync(
            $"UPDATE customers SET first_name = 'name-marker' WHERE id = '{payer.User.CustomerId}'");
        await AddAsync(
            "Deposit", "Pending", payer, payer.AccountId, "777.77", $"{Start}.000009Z", "description-marker");
        // Test sürecinin açtığı istek logu kapanır, appsettings.json olduğu gibi kalır.
        using var api = await ApiClient.StartAsync(
            Db.AppConnection, "Production",
            ("Logging__LogLevel__Microsoft.AspNetCore.Hosting.Diagnostics", null),
            ("Payments__RecoveryIntervalSeconds", "3600"));
        using var http = new HttpClient { BaseAddress = api.BaseAddress };
        var path = $"/api/v1/accounts/{payer.AccountId}/transactions?maxAmount=888.88&limit=1";
        var page = await (await http.SendAsync(HttpMethod.Get, path, payer.Token)).ReadJsonAsync();
        Assert.Equal("description-marker", Names(page));
        var cursor = page.GetProperty("nextCursor").GetString()!;
        Assert.Equal(
            HttpStatusCode.OK,
            (await http.SendAsync(HttpMethod.Get, $"{path}&cursor={cursor}", payer.Token)).StatusCode);
        await (await http.SendAsync(HttpMethod.Get, $"{path}&cursor=cursor-marker", payer.Token))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "INVALID_CURSOR");

        await Db.ExecuteAsync("REVOKE SELECT ON ledger_entries FROM paysync_app");
        try
        {
            await (await http.SendAsync(HttpMethod.Get, $"{path}&cursor={cursor}", payer.Token))
                .AssertProblemAsync(HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
        }
        finally
        {
            await Db.ExecuteAsync("GRANT SELECT ON ledger_entries TO paysync_app");
        }

        await api.WaitForLogAsync("Request failed");
        // EF başarısız komutu loglar, parametre değerleri olmadan.
        Assert.Contains("Failed executing DbCommand", api.Output);
        foreach (var text in new[] { "marker", "888.88", "777.77", "?maxAmount", cursor, payer.AccountNumber })
        {
            Assert.DoesNotContain(text, api.Output);
        }
    }

    private static string Names(JsonElement page) => string.Join(
        ' ', page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("description").GetString()));

    private static string Full(Payer payer, string side) =>
        $"\"{side}Account\":{{\"accountNumber\":\"{payer.AccountNumber}\"}}";

    private static string Masked(Payer payer, string side, string name) =>
        $"\"{side}Account\":{{\"accountNumber\":\"********{payer.AccountNumber[^4..]}\",\"maskedName\":\"{name}\"}}";

    // Alanların tamamı ve sırası; zamanların yalnızca varlığı.
    private static string Describe(JsonElement transaction) => Regex.Replace(
        transaction.GetRawText(), "\"(createdAt|completedAt)\":\"[^\"]+\"", "\"$1\":\"*\"");

    private static string Change(string cursor, Action<byte[]> change)
    {
        var bytes = Base64Url.DecodeFromChars(cursor);
        change(bytes);
        return Base64Url.EncodeToString(bytes);
    }

    private static void WriteValue(byte[] cursor, ulong value) =>
        BinaryPrimitives.WriteUInt64BigEndian(cursor.AsSpan(ValueStart), value);

    private async Task<Payer> AddHistoryAsync()
    {
        var payer = await Fixture.AddPayerAsync();
        var recipientId = await Db.AddAccountAsync(await Db.AddCustomerAsync(CustomerStatus.Active));
        var prefix = Guid.NewGuid().ToString()[..24];
        foreach (var (name, id, type, time, amount) in s_rows)
        {
            await AddAsync(
                type, "Pending", payer, payer.AccountId, amount, time, name,
                type == "Transfer" ? recipientId : null, lastId: id, idPrefix: prefix);
        }

        return payer;
    }

    // Satırı zamanı ve id'siyle doğrudan yazar ve numarasını döndürür. Hesap, yüklemede hedef, diğerlerinde kaynaktır.
    private async Task<string> AddAsync(
        string type,
        string status,
        Payer initiator,
        Guid accountId,
        string amount,
        string createdAt,
        string? description,
        Guid? recipientId = null,
        string recipientName = "A*** Y***",
        int? lastId = null,
        string? idPrefix = null)
    {
        var id = lastId is null ? $"{Guid.NewGuid()}" : $"{idPrefix ?? "ffffffff-ffff-ffff-ffff-"}{lastId:D12}";
        var authorizationId = "NULL";
        var destination = recipientId is null ? "NULL" : $"'{recipientId}'";
        if (type != "Deposit")
        {
            authorizationId = $"'{Guid.NewGuid()}'";
            await Db.ExecuteAsync(Rows.PaymentAuthorization(
                ("id", authorizationId),
                ("user_id", $"'{initiator.User.Id}'"),
                ("type", $"'{type}'"),
                ("source_account_id", $"'{accountId}'"),
                ("destination_account_id", destination),
                ("recipient_masked_name", recipientId is null ? "NULL" : $"'{recipientName}'")));
        }

        await Db.ExecuteAsync(Rows.Transaction(
            ("id", $"'{id}'"),
            ("type", $"'{type}'"),
            ("initiated_by_user_id", $"'{initiator.User.Id}'"),
            ("authorization_id", authorizationId),
            ("idempotency_key", type == "Deposit" ? "gen_random_uuid()::text" : "NULL"),
            ("source_account_id", type == "Deposit" ? "NULL" : $"'{accountId}'"),
            ("destination_account_id", type == "Deposit" ? $"'{accountId}'" : destination),
            ("amount", amount),
            ("description", description is null ? "NULL" : $"'{description}'"),
            ("created_at", $"'{createdAt}'")));
        if (status == "Failed")
        {
            await Db.ExecuteAsync(
                $"""
                UPDATE transactions SET status = 'Failed', error_code = 'INSUFFICIENT_FUNDS', completed_at = created_at
                WHERE id = '{id}'
                """);
        }

        return (await Db.QueryAsync($"SELECT reference_number FROM transactions WHERE id = '{id}'")).Single();
    }

    private Task<HttpResponseMessage> GetAsync(string? token, string path) =>
        Api.Http.SendAsync(HttpMethod.Get, $"/api/v1/{path}", token);

    private async Task<JsonElement> ReadAsync(string token, string path)
    {
        var response = await GetAsync(token, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain(MigratedDatabase.SystemAccountId, body);
        Assert.DoesNotContain("000000000001", body);
        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    private Task<JsonElement> ListAsync(Payer caller, string query) =>
        ReadAsync(caller.Token, $"accounts/{caller.AccountId}/transactions?{query}");

    private async Task<string> ReadCursorAsync(Payer caller, string query) =>
        (await ListAsync(caller, query)).GetProperty("nextCursor").GetString()!;

    // Her 404 aynıdır, kaydın var olduğunu söylemez.
    private async Task AssertNotFoundAsync(string token, string path)
    {
        var response = await GetAsync(token, path);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var problem = await response.AssertProblemAsync(HttpStatusCode.NotFound, "NOT_FOUND");
        Assert.Equal(
            ["code", "status", "title", "traceId", "type"],
            problem.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }
}
