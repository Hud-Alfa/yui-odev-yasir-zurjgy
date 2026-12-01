using System.Buffers.Binary;
using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;
using PaySync.Application.Reports;
using PaySync.Infrastructure.Reports;

namespace PaySync.IntegrationTests;

// Sistem raporları bütün veritabanını sayar, bu yüzden her test kendi yıllarını kullanır.
// Beklenen değerler elle hesaplanmıştır.
public sealed class ReportTests(PaymentFixture fixture) : PaymentTest(fixture), IClassFixture<PaymentFixture>
{
    private const string MaxAmount = "99999999999999999.99";
    private const string MovementRange = "from=2022-05-11&to=2022-05-12";

    // Cursor'ın bayt düzeni; bilerek koddan alınmaz.
    private const int CursorSize = 42;
    private const int ValueStart = 34;

    [Fact]
    public async Task Money_is_counted_once_by_its_type()
    {
        const string day = "from=2020-03-02&to=2020-03-03";
        const string start = "2020-03-02T08:00:00Z";
        var payer = await Fixture.AddPayerAsync();
        var own = payer with { AccountId = await Db.AddAccountAsync(payer.User) };
        var other = await Fixture.AddPayerAsync();
        await PostAsync("Deposit", "100", start, payer);
        await PostAsync("Transfer", "30.10", start, payer, other);
        await PostAsync("Transfer", "20", start, payer, own);
        await PostAsync("Withdrawal", "5.55", start, payer);
        await PostAsync("Withdrawal", "0.10", start, other);
        foreach (var status in new[] { "Pending", "Failed" })
        {
            await AddAsync("Deposit", status, "1000", start, payer);
            await AddAsync("Withdrawal", status, "1000", start, payer);
            await AddAsync("Transfer", status, "1000", start, payer, other);
        }

        var admin = await AddAdminAsync();
        Assert.Equal(
            """{"in":"100.00","out":"5.65","internalTransfers":"50.10"}""", await ReadTextAsync(admin, $"summary?{day}"));
        Assert.Equal(
            ["2020-03-02 100.00 5.65 50.10 5"], await ReadPeriodsAsync(Api.Http, admin, $"{day}&granularity=Daily"));
        Assert.Equal("0.00 100.00 55.65 44.35: 1 2 3 4", Describe(await ReadMovementsAsync(payer, day)));
        Assert.Equal("0.00 20.00 0.00 20.00: 1", Describe(await ReadMovementsAsync(own, day)));
        Assert.Equal("0.00 30.10 0.10 30.00: 1 2", Describe(await ReadMovementsAsync(other, day)));
    }

    // İkinci Api'nin süreci ve veritabanı oturumu başka saat dilimindedir, sonuç değişmemelidir.
    [Fact]
    public async Task Days_and_periods_start_at_midnight_in_istanbul()
    {
        var payer = await Fixture.AddPayerAsync();
        var admin = await AddAdminAsync();
        foreach (var (amount, time) in new[]
        {
            // 2015'te yaz saati (+03:00) 8 Kasım'da bitti, o gün 25 saattir.
            ("0.01", "2015-11-07T20:59:59.999999Z"),
            ("0.02", "2015-11-07T21:00:00Z"),
            ("0.04", "2015-11-08T21:59:59.999999Z"),
            ("0.08", "2015-11-08T22:00:00Z"),
            // Pazar ve yılın son günü, sonra pazartesi ve yılın ilk günü.
            ("1", "2023-12-31T20:59:59.999999Z"),
            ("2", "2023-12-31T21:00:00Z"),
            // 29 Şubat'ın sonu ve 1 Mart.
            ("4", "2024-02-29T20:59:59.999999Z"),
            ("8", "2024-02-29T21:00:00Z"),
            // Pazar ve pazartesi.
            ("16", "2024-03-03T20:59:59.999999Z"),
            ("32", "2024-03-03T21:00:00Z"),
        })
        {
            await PostAsync("Deposit", amount, time, payer);
        }

        var connection = new NpgsqlConnectionStringBuilder(Db.AppConnection) { Timezone = "Pacific/Kiritimati" };
        using var elsewhere = await ApiClient.StartAsync(
            connection.ConnectionString, "Production",
            ("TZ", "America/New_York"), ("Limits__MaxReportDays", "62"), ("Payments__RecoveryIntervalSeconds", "3600"));
        using var http = new HttpClient { BaseAddress = elsewhere.BaseAddress };
        foreach (var client in new[] { Api.Http, http })
        {
            await AssertAsync(client, "Daily", "2015-11-07", "2015-11-10", "0.00 0.15 0.00 0.15: 1 2 3 4",
                "2015-11-07 0.01 0.00 0.00 1", "2015-11-08 0.06 0.00 0.00 2", "2015-11-09 0.08 0.00 0.00 1");
            await AssertAsync(client, "Daily", "2015-11-09", "2015-11-10", "0.07 0.08 0.00 0.15: 4",
                "2015-11-09 0.08 0.00 0.00 1");
            await AssertAsync(client, "Daily", "2023-12-31", "2024-01-02", "0.15 3.00 0.00 3.15: 5 6",
                "2023-12-31 1.00 0.00 0.00 1", "2024-01-01 2.00 0.00 0.00 1");
            await AssertAsync(client, "Weekly", "2023-12-31", "2024-01-09", "0.15 3.00 0.00 3.15: 5 6",
                "2023-12-25 1.00 0.00 0.00 1", "2024-01-01 2.00 0.00 0.00 1", "2024-01-08 0.00 0.00 0.00 0");
            await AssertAsync(client, "Monthly", "2023-12-31", "2024-03-02", "0.15 15.00 0.00 15.15: 5 6 7 8",
                "2023-12-01 1.00 0.00 0.00 1", "2024-01-01 2.00 0.00 0.00 1",
                "2024-02-01 4.00 0.00 0.00 1", "2024-03-01 8.00 0.00 0.00 1");
            await AssertAsync(client, "Daily", "2024-02-28", "2024-03-02", "3.15 12.00 0.00 15.15: 7 8",
                "2024-02-28 0.00 0.00 0.00 0", "2024-02-29 4.00 0.00 0.00 1", "2024-03-01 8.00 0.00 0.00 1");
            await AssertAsync(client, "Weekly", "2024-03-01", "2024-03-05", "7.15 56.00 0.00 63.15: 8 9 10",
                "2024-02-26 24.00 0.00 0.00 2", "2024-03-04 32.00 0.00 0.00 1");
            // Ayın ve haftanın içinde boş aralık da boştur.
            await AssertAsync(client, "Weekly", "2024-03-01", "2024-03-01", "7.15 0.00 0.00 7.15: ");
            await AssertAsync(client, "Monthly", "2024-03-02", "2024-03-02", "15.15 0.00 0.00 15.15: ");
        }

        Assert.Equal(
            HttpStatusCode.OK, (await GetAsync(admin, "summary?from=2023-12-31&to=2024-03-02", http)).StatusCode);
        await (await GetAsync(admin, "summary?from=2023-12-31&to=2024-03-03", http))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "REPORT_RANGE_TOO_LARGE");

        // Yalnızca yükleme var: hesabın giriş toplamı sistemin giriş toplamıdır.
        async Task AssertAsync(
            HttpClient client, string granularity, string from, string to, string movements, params string[] periods)
        {
            var range = $"from={from}&to={to}";
            Assert.Equal(periods, await ReadPeriodsAsync(client, admin, $"{range}&granularity={granularity}"));
            Assert.Equal(movements, Describe(await ReadMovementsAsync(payer, range, client)));
            Assert.Equal(
                $$"""{"in":"{{movements.Split(' ')[1]}}","out":"0.00","internalTransfers":"0.00"}""",
                await ReadTextAsync(admin, $"summary?{range}", client));
        }
    }

    [Theory]
    [InlineData("from=2022-05-01&to=2022-05-11", "0.00 0.00 0.00 0.00: ")]
    [InlineData("from=2022-05-01&to=2022-05-12", "0.00 105.50 40.00 65.50: 1 2 3 4")]
    [InlineData(MovementRange, "0.00 105.50 40.00 65.50: 1 2 3 4")]
    [InlineData("from=2022-05-12&to=2022-05-13", "65.50 1.25 0.00 66.75: 5")]
    [InlineData("from=2022-05-11&to=2022-05-13", "0.00 106.75 40.00 66.75: 1 2 3 4 5")]
    [InlineData("from=2022-05-13&to=2022-06-01", "66.75 0.00 0.00 66.75: ")]
    [InlineData("from=2022-05-11&to=2022-05-11", "0.00 0.00 0.00 0.00: ")]
    [InlineData("from=2022-05-12&to=2022-05-12", "65.50 0.00 0.00 65.50: ")]
    public async Task Account_report_balances(string range, string expected)
    {
        var payer = await AddMovementsAsync();
        var idle = payer with { AccountId = await Db.AddAccountAsync(payer.User) };

        Assert.Equal(expected, Describe(await ReadMovementsAsync(payer, range)));
        Assert.Equal("0.00 0.00 0.00 0.00: ", Describe(await ReadMovementsAsync(idle, range)));
    }

    // Son sayfa her dizide tam doludur; hesabın aralıktan sonra bir hareketi daha vardır.
    [Theory]
    [InlineData(4)]
    [InlineData(2, 2)]
    [InlineData(1, 2, 1)]
    [InlineData(1, 1, 1, 1)]
    public async Task Pages_have_every_movement_once_and_the_totals_of_the_range(params int[] limits)
    {
        var payer = await AddMovementsAsync();
        var versions = new List<string>();
        string? cursor = null;

        foreach (var limit in limits)
        {
            var page = await ReadMovementsAsync(
                payer, $"{MovementRange}&limit={limit}{(cursor is null ? "" : $"&cursor={cursor}")}");
            var parts = Describe(page).Split(": ");
            Assert.Equal("0.00 105.50 40.00 65.50", parts[0]);
            Assert.Equal(limit, page.GetProperty("items").GetArrayLength());
            versions.Add(parts[1]);
            cursor = page.TryGetProperty("nextCursor", out var next) ? next.GetString() : null;
            Assert.Equal(versions.Count < limits.Length, cursor is not null);
        }

        Assert.Equal("1 2 3 4", string.Join(' ', versions));
    }

    [Fact]
    public async Task Movement_hides_the_other_side()
    {
        const string day = "from=2019-04-01&to=2019-04-02";
        var sender = await Fixture.AddPayerAsync();
        var recipient = await Fixture.AddPayerAsync();
        var stranger = await Fixture.AddPayerAsync();
        var admin = await AddAdminAsync();
        // Onaylanan ad "A*** Y***" idi; alıcının sonraki adı görünmez.
        await RenameAsync(recipient, "Eve", "Eren");
        await RenameAsync(sender, "Can", "Kaya");
        var deposit = await PostAsync("Deposit", "100", "2019-04-01T10:00:00Z", sender);
        var transfer = await PostAsync("Transfer", "30", "2019-04-01T11:00:00Z", sender, recipient);

        foreach (var status in new[] { "Active", "Suspended" })
        {
            await Db.ExecuteAsync(
                $"""
                UPDATE customers SET status = '{status}'
                WHERE id IN ('{sender.User.CustomerId}', '{recipient.User.CustomerId}')
                """);

            await AssertAsync(
                sender.Token, sender,
                Report("100.00", "30.00", "70.00",
                    Item(1, deposit, "Deposit", "Credit", "100.00", "100.00", "10", "", Full(sender)),
                    Item(2, transfer, "Transfer", "Debit", "30.00", "70.00", "11", Full(sender),
                        Masked(recipient, "A*** Y***"))));
            await AssertAsync(
                recipient.Token, recipient,
                Report("30.00", "0.00", "30.00",
                    Item(1, transfer, "Transfer", "Credit", "30.00", "30.00", "11", Masked(sender, "C*** K***"),
                        Full(recipient))));
        }

        await AssertAsync(
            admin, sender,
            Report("100.00", "30.00", "70.00",
                Item(1, deposit, "Deposit", "Credit", "100.00", "100.00", "10", "", Masked(sender, "C*** K***")),
                Item(2, transfer, "Transfer", "Debit", "30.00", "70.00", "11", Masked(sender, "C*** K***"),
                    Masked(recipient, "A*** Y***"))));

        // Her 404 aynıdır, hesabın var olduğunu söylemez.
        foreach (var (token, account) in new[]
        {
            (stranger.Token, $"{sender.AccountId}"), (recipient.Token, $"{sender.AccountId}"),
            (stranger.Token, $"{Guid.NewGuid()}"), (stranger.Token, MigratedDatabase.SystemAccountId),
            (admin, MigratedDatabase.SystemAccountId), (admin, $"{Guid.NewGuid()}"),
        })
        {
            var response = await GetAsync(token, $"accounts/{account}/movements?{day}");
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            var problem = await response.AssertProblemAsync(HttpStatusCode.NotFound, "NOT_FOUND");
            Assert.Equal(
                ["code", "status", "title", "traceId", "type"],
                problem.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        }

        async Task AssertAsync(string token, Payer account, string expected) => Assert.Equal(
            expected, await ReadTextAsync(token, $"accounts/{account.AccountId}/movements?{day}"));

        // Cevabın tamamı karşılaştırılır; başka alan olamaz.
        static string Report(string credit, string debit, string closing, params string[] items) =>
            $"{{\"openingBalance\":\"0.00\",\"in\":\"{credit}\",\"out\":\"{debit}\","
            + $"\"closingBalance\":\"{closing}\",\"items\":[{string.Join(',', items)}]}}";

        static string Item(
            int version, string reference, string type, string direction, string amount, string balance, string hour,
            string source, string destination) =>
            $"{{\"accountVersion\":{version},\"reference\":\"{reference}\",\"type\":\"{type}\","
            + $"\"direction\":\"{direction}\",\"amount\":\"{amount}\",\"currency\":\"TRY\","
            + $"\"balanceAfter\":\"{balance}\",\"postedAt\":\"2019-04-01T{hour}:00:00+00:00\",\"description\":\"Rent\""
            + (source.Length == 0 ? "" : $",\"sourceAccount\":{source}")
            + $",\"destinationAccount\":{destination}}}";

        static string Full(Payer payer) => $"{{\"accountNumber\":\"{payer.AccountNumber}\"}}";

        static string Masked(Payer payer, string name) =>
            $"{{\"accountNumber\":\"********{payer.AccountNumber[^4..]}\",\"maskedName\":\"{name}\"}}";
    }

    [Fact]
    public async Task Damaged_cursor_is_rejected()
    {
        var payer = await AddMovementsAsync();
        var cursor = await ReadCursorAsync(payer, MovementRange);
        Assert.Equal(CursorSize, Base64Url.DecodeFromChars(cursor).Length);

        foreach (var damaged in new[]
        {
            "", "%20", "x", "%00", new string('A', 56), new string('A', 4000),
            cursor[..^1], cursor[..^4], $"{cursor}A", $"{cursor}AAAA", $"{cursor}=", $"{cursor[..^1]}=",
            $"{cursor[..^1]}%20", $"%C5%9F{cursor[1..]}", $"{cursor[..^1]}%2B", $"{cursor}&cursor={cursor}",
            Change(cursor, bytes => bytes[0] = 2),
            Change(cursor, bytes => bytes[1] = 2),
            Change(cursor, bytes => bytes[2] ^= 1),
            Change(cursor, bytes => WriteValue(bytes, 0)),
            Change(cursor, bytes => WriteValue(bytes, -1)),
        })
        {
            await AssertInvalidCursorAsync(payer, $"{MovementRange}&cursor={damaged}");
        }

        // İmzasız cursor yalnızca aralığın içinde ilerletir: öncesi ve sonrası açılmaz.
        var second = $"from=2022-05-12&to=2022-05-13&cursor={MovementCursor.Encode(
            1, payer.AccountId, new ReportRange(new DateOnly(2022, 5, 12), new DateOnly(2022, 5, 13)))}";
        Assert.Equal("65.50 1.25 0.00 66.75: 5", Describe(await ReadMovementsAsync(payer, second)));
        Assert.Equal(
            "0.00 105.50 40.00 65.50: ",
            Describe(await ReadMovementsAsync(
                payer, $"{MovementRange}&cursor={Change(cursor, bytes => WriteValue(bytes, long.MaxValue))}")));
    }

    [Fact]
    public async Task Cursor_belongs_to_its_report_account_and_range()
    {
        var payer = await AddMovementsAsync();
        var own = payer with { AccountId = await Db.AddAccountAsync(payer.User) };
        var stranger = await Fixture.AddPayerAsync();
        var cursor = await ReadCursorAsync(payer, MovementRange);
        Assert.Equal(
            "2 3 4", Describe(await ReadMovementsAsync(payer, $"{MovementRange}&limit=3&cursor={cursor}")).Split(": ")[1]);

        await AssertInvalidCursorAsync(own, $"{MovementRange}&cursor={cursor}");
        await AssertInvalidCursorAsync(payer, $"from=2022-05-10&to=2022-05-12&cursor={cursor}");
        await AssertInvalidCursorAsync(payer, $"from=2022-05-11&to=2022-05-13&cursor={cursor}");

        var history = $"/api/v1/accounts/{payer.AccountId}/transactions";
        await (await Api.Http.SendAsync(HttpMethod.Get, $"{history}?cursor={cursor}", payer.Token))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "INVALID_CURSOR");
        var page = await (await Api.Http.SendAsync(HttpMethod.Get, $"{history}?limit=1", payer.Token)).ReadJsonAsync();
        await AssertInvalidCursorAsync(payer, $"{MovementRange}&cursor={page.GetProperty("nextCursor")}");

        // Bağlamı doğru olan cursor da erişim vermez.
        foreach (var text in new[] { cursor, "x" })
        {
            await (await GetAsync(stranger.Token, $"accounts/{payer.AccountId}/movements?{MovementRange}&cursor={text}"))
                .AssertProblemAsync(HttpStatusCode.NotFound, "NOT_FOUND");
        }
    }

    [Fact]
    public async Task Both_queries_of_the_account_report_see_one_snapshot()
    {
        const string day = "from=2018-06-01&to=2018-06-02";
        const string time = "2018-06-01T10:00:00Z";
        var sender = await Fixture.AddPayerAsync();
        var recipient = await Fixture.AddPayerAsync();
        await PostAsync("Deposit", "100", time, sender);
        await PostAsync("Transfer", "30", time, sender, recipient);
        var commands = new List<string>();
        Api.Faults.Executing = async command =>
        {
            commands.Add(command);
            // İlk sorgu bitti, hareketleri okuyan sorgu henüz gönderilmedi.
            if (command.Contains("JOIN transactions", StringComparison.Ordinal))
            {
                Api.Faults.Executing = null;
                await PostAsync("Transfer", "5", time, sender, recipient);
                await RenameAsync(sender, "Can", "Kaya");
            }
        };

        Assert.Equal("0.00 30.00 0.00 30.00: 1 A*** Y***", await ReadAsync());

        Assert.Equal("0.00 35.00 0.00 35.00: 1 2 C*** K***", await ReadAsync());
        Assert.Contains("SET TRANSACTION READ ONLY", commands);
        Assert.Single(commands, c => c.Contains("FILTER", StringComparison.Ordinal));
        var page = Assert.Single(commands, c => c.Contains("JOIN transactions", StringComparison.Ordinal));
        Assert.Matches(@"ORDER BY \w+\.account_version\s+LIMIT @", page);
        Assert.EndsWith(".account_version", page.TrimEnd(), StringComparison.Ordinal);
        Assert.DoesNotContain(commands, c => Regex.IsMatch(c, "OFFSET|FOR (NO KEY )?UPDATE|FOR (KEY )?SHARE"));

        async Task<string> ReadAsync()
        {
            var report = await ReadMovementsAsync(recipient, day);
            var names = report.GetProperty("items").EnumerateArray()
                .Select(i => i.GetProperty("sourceAccount").GetProperty("maskedName").GetString()).Distinct();
            return $"{Describe(report)} {Assert.Single(names)}";
        }
    }

    [Fact]
    public async Task Stats_count_by_creation_time_and_money_by_posting_time()
    {
        var payer = await Fixture.AddPayerAsync();
        var other = await Fixture.AddPayerAsync();
        var admin = await AddAdminAsync();
        // 10 Haziran'ın son anında oluşturuldu, para 11 Haziran'ın ilk anında taşındı.
        await PostAsync("Deposit", "50", "2021-06-10T21:00:00Z", payer, createdAt: "2021-06-10T20:59:59.999999Z");
        await AddAsync("Deposit", "Pending", "1", "2021-06-11T21:00:00Z", payer);
        await AddAsync("Deposit", "Failed", "1", "2021-06-13T20:59:59.999999Z", payer);
        await PostAsync("Withdrawal", "1", "2021-06-14T10:00:00Z", payer);
        await PostAsync("Transfer", "1", "2021-06-14T10:00:00Z", payer, other);
        await AddAsync("Withdrawal", "Failed", "1", "2021-06-14T10:00:00Z", payer);
        await AddAsync("Withdrawal", "Pending", "1", "2021-06-14T10:00:00Z", payer);
        await AddAsync("Deposit", "Failed", "1", "2021-06-14T10:00:00Z", payer);
        await AddAsync("Deposit", "Failed", "1", "2021-06-14T10:00:00Z", payer);

        await AssertStatsAsync("from=2021-06-10&to=2021-06-11", 0, 1, 0, ",\"successRate\":1");
        await AssertStatsAsync("from=2021-06-11&to=2021-06-12", 0, 0, 0, "");
        await AssertMoneyAsync("from=2021-06-10&to=2021-06-11", "0.00");
        await AssertMoneyAsync("from=2021-06-11&to=2021-06-12", "50.00");

        await AssertStatsAsync("from=2021-06-12&to=2021-06-13", 1, 0, 0, "");
        await AssertStatsAsync("from=2021-06-13&to=2021-06-14", 0, 0, 1, ",\"successRate\":0");
        await AssertStatsAsync("from=2021-06-14&to=2021-06-14", 0, 0, 0, "");
        const string mixed = "from=2021-06-14&to=2021-06-15";
        await AssertStatsAsync(mixed, 1, 2, 3, ",\"successRate\":0.4");
        await AssertStatsAsync($"{mixed}&type=Withdrawal", 1, 1, 1, ",\"successRate\":0.5");
        await AssertStatsAsync($"{mixed}&type=deposit", 0, 0, 2, ",\"successRate\":0");
        await AssertStatsAsync($"{mixed}&type=Transfer", 0, 1, 0, ",\"successRate\":1");
        await AssertStatsAsync("from=2021-06-10&to=2021-06-15", 2, 3, 4, ",\"successRate\":0.4286");

        async Task AssertStatsAsync(string query, int pending, int succeeded, int failed, string rate) => Assert.Equal(
            $"{{\"pending\":{pending},\"succeeded\":{succeeded},\"failed\":{failed}{rate}}}",
            await ReadTextAsync(admin, $"transaction-stats?{query}"));

        async Task AssertMoneyAsync(string range, string credit) => Assert.Equal(
            $$"""{"in":"{{credit}}","out":"0.00","internalTransfers":"0.00"}""",
            await ReadTextAsync(admin, $"summary?{range}"));
    }

    [Theory]
    [InlineData(1, 2, "0.3333")]
    [InlineData(2, 1, "0.6667")]
    // Tam 0.03125 ve 0.09375; bankacı yuvarlaması ilkini 0.0312 yapardı.
    [InlineData(1, 31, "0.0313")]
    [InlineData(3, 29, "0.0938")]
    public void Success_rate_is_rounded_half_up(long succeeded, long failed, string expected) => Assert.Equal(
        decimal.Parse(expected, CultureInfo.InvariantCulture), new TransactionStats(9, succeeded, failed).SuccessRate);

    [Theory]
    [InlineData("to=2022-01-02", "from")]
    [InlineData("from=2022-01-01", "to")]
    [InlineData("from=&to=2022-01-02", "from")]
    [InlineData("from=2022-01-01&to=%20", "to")]
    [InlineData("from=2022-01-01&from=2022-01-01&to=2022-01-02", "from")]
    [InlineData("from=2022-01-01&to=2022-01-02&TO=2022-01-03", "to")]
    [InlineData("from=2022-1-1&to=2022-01-02", "from")]
    [InlineData("from=2022-01-01T00:00:00Z&to=2022-01-02", "from")]
    [InlineData("from=0000-01-01&to=2022-01-02", "from")]
    [InlineData("from=2022-01-01&to=2023-02-29", "to")]
    [InlineData("from=2022-01-01&to=10000-01-01", "to")]
    [InlineData("from=2022-01-02&to=2022-01-01", "to")]
    public async Task Invalid_range_is_rejected_by_every_report(string query, string field)
    {
        var payer = await Fixture.AddPayerAsync();
        var admin = await AddAdminAsync();

        foreach (var report in Reports(payer))
        {
            await AssertInvalidAsync(admin, report + query, field);
        }
    }

    [Theory]
    [InlineData("accounts/{id}/movements?limit=0", "limit")]
    [InlineData("accounts/{id}/movements?limit=101", "limit")]
    [InlineData("accounts/{id}/movements?limit=99999999999", "limit")]
    [InlineData("accounts/{id}/movements?limit=", "limit")]
    [InlineData("accounts/{id}/movements?limit=1&limit=2", "limit")]
    [InlineData("periods?", "granularity")]
    [InlineData("periods?granularity=", "granularity")]
    [InlineData("periods?granularity=Yearly", "granularity")]
    [InlineData("periods?granularity=0", "granularity")]
    [InlineData("periods?granularity=Daily,Weekly", "granularity")]
    [InlineData("periods?granularity=Daily&granularity=Daily", "granularity")]
    [InlineData("transaction-stats?type=", "type")]
    [InlineData("transaction-stats?type=Refund", "type")]
    [InlineData("transaction-stats?type=1", "type")]
    [InlineData("transaction-stats?type=Deposit&type=Deposit", "type")]
    public async Task Invalid_parameter_is_rejected(string path, string field) => await AssertInvalidAsync(
        await AddAdminAsync(),
        $"{path.Replace("{id}", $"{Guid.NewGuid()}")}&from=2022-01-01&to=2022-01-02",
        field);

    [Theory]
    [InlineData("from=2027-01-01&to=2028-01-02", true)]
    [InlineData("from=2027-01-01&to=2028-01-03", false)]
    [InlineData("from=0001-01-01&to=9999-12-31", false)]
    [InlineData("from=0001-01-01&to=0001-01-01", true)]
    [InlineData("from=0001-01-01&to=0002-01-02", true)]
    [InlineData("from=9998-12-30&to=9999-12-31", true)]
    [InlineData("from=9999-12-31&to=9999-12-31", true)]
    public async Task Range_has_at_most_366_days(string query, bool allowed)
    {
        var payer = await Fixture.AddPayerAsync();
        var admin = await AddAdminAsync();

        foreach (var report in Reports(payer))
        {
            var response = await GetAsync(admin, report + query);
            if (allowed)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
            else
            {
                await response.AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "REPORT_RANGE_TOO_LARGE");
            }
        }
    }

    [Theory]
    [InlineData("from=0001-01-01&to=0002-01-02", "Daily", 366, "0001-01-01", "0002-01-01")]
    [InlineData("from=9998-12-30&to=9999-12-31", "Daily", 366, "9998-12-30", "9999-12-30")]
    [InlineData("from=9998-12-30&to=9999-12-31", "Weekly", 53, "9998-12-28", "9999-12-27")]
    [InlineData("from=9998-12-30&to=9999-12-31", "Monthly", 13, "9998-12-01", "9999-12-01")]
    [InlineData("from=0001-01-03&to=0001-01-04", "Weekly", 1, "0001-01-01", "0001-01-01")]
    public async Task Every_period_at_the_calendar_limits_is_listed_once(
        string query, string granularity, int count, string first, string last)
    {
        var periods = await ReadPeriodsAsync(Api.Http, await AddAdminAsync(), $"{query}&granularity={granularity}");

        Assert.Equal(count, periods.Count);
        Assert.Equal(periods.Distinct().Order(StringComparer.Ordinal), periods);
        Assert.Equal($"{first} 0.00 0.00 0.00 0", periods[0]);
        Assert.Equal($"{last} 0.00 0.00 0.00 0", periods[^1]);
    }

    [Fact]
    public async Task Total_can_exceed_the_column_and_decimal()
    {
        const string day = "from=2017-01-01&to=2017-01-02";
        const string time = "2017-01-01T10:00:00Z";
        var payer = await Fixture.AddPayerAsync();
        var admin = await AddAdminAsync();
        await PostAsync("Deposit", MaxAmount, time, payer);
        await PostAsync("Withdrawal", MaxAmount, time, payer);
        await PostAsync("Deposit", MaxAmount, time, payer);

        Assert.Equal(
            $"0.00 199999999999999999.98 {MaxAmount} {MaxAmount}: 1 2 3", Describe(await ReadMovementsAsync(payer, day)));
        await AssertSystemAsync(Api.Http, "199999999999999999.98", MaxAmount);

        // Gerçek defter decimal sınırına ancak milyarlarca satırla ulaşır. Aynı sorgular burada search_path ile
        // büyük tutarlı küçük bir defter kopyasını okur; gerçek tablo ve kısıtları değişmez.
        await using (var session = await Db.OpenAdminAsync())
        {
            await session.ExecuteAsync(
                $"""
                CREATE SCHEMA wide;
                CREATE TABLE wide.ledger_entries AS SELECT * FROM public.ledger_entries WHERE false;
                ALTER TABLE wide.ledger_entries ALTER COLUMN amount TYPE numeric;
                INSERT INTO wide.ledger_entries
                SELECT id, transaction_id, account_id, direction,
                    CASE account_version WHEN 1 THEN 500000000000000000000000000.00
                        WHEN 3 THEN 500000000000000000000000000.01 ELSE amount END,
                    balance_after, account_version, posted_at
                FROM public.ledger_entries WHERE account_id = '{payer.AccountId}';
                GRANT USAGE ON SCHEMA wide TO paysync_app;
                GRANT SELECT ON wide.ledger_entries TO paysync_app;
                """);
            await session.CommitAsync();
        }

        const string total = "1000000000000000000000000000.01";
        Assert.False(decimal.Parse(total, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) == total);
        var connection = new NpgsqlConnectionStringBuilder(Db.AppConnection) { SearchPath = "wide, public" };
        using var api = await ApiClient.StartAsync(
            connection.ConnectionString, "Production", ("Payments__RecoveryIntervalSeconds", "3600"));
        using var http = new HttpClient { BaseAddress = api.BaseAddress };
        Assert.Equal(
            $"0.00 {total} {MaxAmount} {MaxAmount}: 1 2 3", Describe(await ReadMovementsAsync(payer, day, http)));
        await AssertSystemAsync(http, total, MaxAmount);

        async Task AssertSystemAsync(HttpClient client, string credit, string debit)
        {
            Assert.Equal(
                $$"""{"in":"{{credit}}","out":"{{debit}}","internalTransfers":"0.00"}""",
                await ReadTextAsync(admin, $"summary?{day}", client));
            Assert.Equal(
                [$"2017-01-01 {credit} {debit} 0.00 3"],
                await ReadPeriodsAsync(client, admin, $"{day}&granularity=Monthly"));
        }
    }

    private static string[] Reports(Payer payer) =>
    [
        $"accounts/{payer.AccountId}/movements?", "summary?", "transaction-stats?",
        "periods?granularity=Daily&", "periods?granularity=Weekly&", "periods?granularity=Monthly&",
    ];

    /// <summary>"açılış giriş çıkış kapanış: sürümler"</summary>
    private static string Describe(JsonElement report)
    {
        string[] names = ["openingBalance", "in", "out", "closingBalance"];
        return string.Join(' ', names.Select(name => report.GetProperty(name).GetString())) + ": "
            + string.Join(
                ' ', report.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("accountVersion").GetInt64()));
    }

    private static string Change(string cursor, Action<byte[]> change)
    {
        var bytes = Base64Url.DecodeFromChars(cursor);
        change(bytes);
        return Base64Url.EncodeToString(bytes);
    }

    private static void WriteValue(byte[] cursor, long value) =>
        BinaryPrimitives.WriteInt64BigEndian(cursor.AsSpan(ValueStart), value);

    // Bakiyeler sırayla 100, 70, 75.50, 65.50, 66.75. İlk üçü 11 Mayıs'ın ilk anında, son ikisi gün sınırındadır.
    private async Task<Payer> AddMovementsAsync()
    {
        var payer = await Fixture.AddPayerAsync();
        await PostAsync("Deposit", "100", "2022-05-10T21:00:00Z", payer);
        await PostAsync("Withdrawal", "30", "2022-05-10T21:00:00Z", payer);
        await PostAsync("Deposit", "5.5", "2022-05-10T21:00:00Z", payer);
        await PostAsync("Withdrawal", "10", "2022-05-11T20:59:59.999999Z", payer);
        await PostAsync("Deposit", "1.25", "2022-05-11T21:00:00Z", payer);
        return payer;
    }

    private async Task<string> AddAdminAsync() => await Db.AddTokenAsync(await Db.AddAdminAsync());

    private Task RenameAsync(Payer payer, string first, string last) => Db.ExecuteAsync(
        $"UPDATE customers SET first_name = '{first}', last_name = '{last}' WHERE id = '{payer.User.CustomerId}'");

    // Geçmiş tarihli ama geçerli işlem: hesaplar, iki defter satırı ve durum tek transaction'da, trigger'lar açıkken.
    // Numarasını döndürür. Çağıranlar hesap içinde zamanı geri götürmez.
    private async Task<string> PostAsync(
        string type, string amount, string postedAt, Payer payer, Payer? recipient = null, string? createdAt = null)
    {
        var id = await AddAsync(type, "Pending", amount, createdAt ?? postedAt, payer, recipient);
        await using var session = await Db.OpenAsync();
        await AddEntryAsync("Debit", type == "Deposit" ? null : payer, "-");
        await AddEntryAsync("Credit", type switch { "Deposit" => payer, "Transfer" => recipient, _ => null }, "+");
        await session.ExecuteAsync(
            $"UPDATE transactions SET status = 'Succeeded', completed_at = '{postedAt}' WHERE id = '{id}'");
        var reference = await session.QueryAsync($"SELECT reference_number FROM transactions WHERE id = '{id}'");
        await session.CommitAsync();
        return reference.Single();

        async Task AddEntryAsync(string direction, Payer? owner, string sign)
        {
            if (owner is not null)
            {
                Assert.Equal(1, await session.ExecuteAsync(
                    $"""
                    UPDATE accounts SET balance = balance {sign} {amount}, version = version + 1
                    WHERE id = '{owner.AccountId}'
                    """));
            }

            var account = owner?.AccountId.ToString() ?? MigratedDatabase.SystemAccountId;
            await session.ExecuteAsync(Rows.LedgerEntry(
                ("transaction_id", $"'{id}'"),
                ("account_id", $"'{account}'"),
                ("direction", $"'{direction}'"),
                ("amount", amount),
                ("balance_after", $"(SELECT balance FROM accounts WHERE id = '{account}')"),
                ("account_version", $"(SELECT version FROM accounts WHERE id = '{account}')"),
                ("posted_at", $"'{postedAt}'")));
        }
    }

    private async Task<Guid> AddAsync(
        string type, string status, string amount, string createdAt, Payer payer, Payer? recipient = null)
    {
        var id = Guid.NewGuid();
        var account = $"'{payer.AccountId}'";
        var destination = recipient is null ? "NULL" : $"'{recipient.AccountId}'";
        var authorization = type == "Deposit" ? "NULL" : $"'{Guid.NewGuid()}'";
        if (type != "Deposit")
        {
            await Db.ExecuteAsync(Rows.PaymentAuthorization(
                ("id", authorization),
                ("user_id", $"'{payer.User.Id}'"),
                ("type", $"'{type}'"),
                ("source_account_id", account),
                ("destination_account_id", destination),
                ("recipient_masked_name", recipient is null ? "NULL" : "'A*** Y***'")));
        }

        await Db.ExecuteAsync(Rows.Transaction(
            ("id", $"'{id}'"),
            ("type", $"'{type}'"),
            ("initiated_by_user_id", $"'{payer.User.Id}'"),
            ("authorization_id", authorization),
            ("idempotency_key", type == "Deposit" ? "gen_random_uuid()::text" : "NULL"),
            ("source_account_id", type == "Deposit" ? "NULL" : account),
            ("destination_account_id", type == "Deposit" ? account : destination),
            ("amount", amount),
            ("description", "'Rent'"),
            ("created_at", $"'{createdAt}'")));
        if (status == "Failed")
        {
            await Db.ExecuteAsync(
                $"""
                UPDATE transactions SET status = 'Failed', error_code = 'INSUFFICIENT_FUNDS', completed_at = created_at
                WHERE id = '{id}'
                """);
        }

        return id;
    }

    private Task<HttpResponseMessage> GetAsync(string? token, string path, HttpClient? http = null) =>
        (http ?? Api.Http).SendAsync(HttpMethod.Get, $"/api/v1/reports/{path}", token);

    private async Task<string> ReadTextAsync(string token, string path, HttpClient? http = null)
    {
        var response = await GetAsync(token, path, http);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return await response.Content.ReadAsStringAsync(Ct);
    }

    private async Task<JsonElement> ReadMovementsAsync(Payer payer, string query, HttpClient? http = null) =>
        JsonSerializer.Deserialize<JsonElement>(
            await ReadTextAsync(payer.Token, $"accounts/{payer.AccountId}/movements?{query}", http));

    private async Task<string> ReadCursorAsync(Payer payer, string range) =>
        (await ReadMovementsAsync(payer, $"{range}&limit=1")).GetProperty("nextCursor").GetString()!;

    /// <summary>"başlangıç giriş çıkış iç-transfer sayı"</summary>
    private async Task<List<string>> ReadPeriodsAsync(HttpClient http, string admin, string query) =>
        JsonSerializer.Deserialize<JsonElement>(await ReadTextAsync(admin, $"periods?{query}", http))
            .EnumerateArray()
            .Select(period =>
            {
                Assert.Equal(
                    ["periodStart", "in", "out", "internalTransfers", "count"],
                    period.EnumerateObject().Select(p => p.Name));
                return string.Join(' ', period.EnumerateObject().Select(p => p.Value.ToString()));
            }).ToList();

    private async Task AssertInvalidAsync(string admin, string path, string field)
    {
        var problem = await (await GetAsync(admin, path))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(field, Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
    }

    private async Task AssertInvalidCursorAsync(Payer payer, string query) =>
        await (await GetAsync(payer.Token, $"accounts/{payer.AccountId}/movements?{query}"))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "INVALID_CURSOR");
}
