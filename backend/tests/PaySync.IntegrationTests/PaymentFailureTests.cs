using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PaySync.Domain.Payments;
using PaySync.Infrastructure.Persistence;

namespace PaySync.IntegrationTests;

public sealed class PaymentFailureTests(PaymentFixture fixture)
    : PaymentTest(fixture), IClassFixture<PaymentFixture>
{
    private const string WrongPin = PaymentFixture.WrongPin;

    private Payer _payer = null!;
    private JsonElement _authorization;

    public override async ValueTask InitializeAsync()
    {
        _payer = await Fixture.AddPayerAsync(50);
        _authorization = await Fixture.PrepareAsync(_payer, "10");
        Api.Faults.Reset();
    }

    [Fact]
    public async Task Failure_before_the_first_commit_undoes_everything()
    {
        await Db.ExecuteAsync(
            $"UPDATE pin_credentials SET failed_attempts = 2 WHERE user_id = '{_payer.User.Id}'");
        Api.Faults.Executing = FailOn("INSERT INTO transactions");

        await AssertUnavailableAsync(Fixture.ConfirmAsync(_payer, _authorization), isRecorded: false);

        Assert.Equal("2 unused", await Fixture.ReadAuthorizationAsync(_authorization));
        Assert.Equal(["Deposit Succeeded 2"], await Fixture.ReadTransactionsAsync(_payer));
    }

    [Fact]
    public async Task Failure_after_the_first_commit_leaves_the_payment_to_recovery()
    {
        Api.Faults.Executing = FailOn("SELECT * FROM transactions WHERE id");

        var reference = await AssertUnavailableAsync(
            Fixture.ConfirmAsync(_payer, _authorization), isRecorded: true);
        Assert.Equal("0 used", await Fixture.ReadAuthorizationAsync(_authorization));
        Assert.Equal(
            ["Deposit Succeeded 2", "Withdrawal Pending 0"], await Fixture.ReadTransactionsAsync(_payer));

        // Başka çağrının işlemine dokunulmaz ve PIN'e bakılmaz.
        Api.Faults.Reset();
        var repeated = await Fixture.ConfirmAsync(_payer, _authorization, WrongPin);
        var pending = await repeated.AssertProblemAsync(HttpStatusCode.Conflict, "TRANSACTION_IN_PROGRESS");
        Assert.Equal(reference, pending.GetProperty("transactionReference").GetString());
        Assert.NotNull(repeated.Headers.RetryAfter);

        Api.Clock.Offset = TimeSpan.FromMinutes(3);
        Assert.NotEqual(0, await Api.Recovery.RecoverAsync(Ct));
        var failed = await (await Fixture.ConfirmAsync(_payer, _authorization, WrongPin))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "PROCESSING_TIMEOUT");
        Assert.Equal(reference, failed.GetProperty("transactionReference").GetString());
        Assert.Equal("0 used", await Fixture.ReadAuthorizationAsync(_authorization));
        Assert.Equal("50.00 1", await Fixture.ReadAccountAsync(_payer));
    }

    // Onay TX1'de PIN'i, yükleme TX2'de hesabı beklerken istemci bağlantıyı keser.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Payment_is_completed_although_the_client_disconnects(bool isDeposit)
    {
        await using var api = await PaymentApi.StartAsync(Db.AppConnection);
        using var disconnect = new CancellationTokenSource();
        await using (var blocker = await Db.OpenAsync())
        {
            await blocker.ExecuteAsync(isDeposit
                ? $"SELECT 1 FROM accounts WHERE id = '{_payer.AccountId}' FOR NO KEY UPDATE"
                : $"SELECT 1 FROM pin_credentials WHERE user_id = '{_payer.User.Id}' FOR NO KEY UPDATE");
            var request = isDeposit
                ? Fixture.DepositAsync(_payer, "10", http: api.Http, disconnect: disconnect)
                : Fixture.ConfirmAsync(_payer, _authorization, http: api.Http, disconnect: disconnect);
            await blocker.WaitForBlockedAsync();
            await disconnect.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
            await api.Disconnected.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        }

        var expected = isDeposit ? "60.00 2" : "40.00 2";
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (await Fixture.ReadAccountAsync(_payer) != expected)
        {
            Assert.True(DateTime.UtcNow < deadline, "The payment was not completed.");
            await Task.Delay(50, Ct);
        }
    }

    // Proxy her COMMIT'i sunucuya iletir, cevabını kaybeder ve bağlantıyı kapatır: hem TX1'de hem TX2'de.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Lost_answers_to_the_commits_do_not_lose_or_repeat_the_payment(bool isDeposit)
    {
        await WithLostCommitAnswersAsync(async api =>
        {
            var response = isDeposit
                ? await Fixture.DepositAsync(_payer, "10", http: api.Http)
                : await Fixture.ConfirmAsync(_payer, _authorization, http: api.Http);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal(2, api.Faults.Attempts);
        });

        Assert.Equal(
            ["Deposit Succeeded 2", isDeposit ? "Deposit Succeeded 2" : "Withdrawal Succeeded 2"],
            await Fixture.ReadTransactionsAsync(_payer));
        Assert.Equal(isDeposit ? "60.00 2" : "40.00 2", await Fixture.ReadAccountAsync(_payer));
    }

    [Fact]
    public async Task Lost_answer_to_the_commit_of_a_wrong_pin_is_not_retried()
    {
        await WithLostCommitAnswersAsync(async api =>
        {
            await AssertUnavailableAsync(
                Fixture.ConfirmAsync(_payer, _authorization, WrongPin, http: api.Http), isRecorded: false);

            Assert.Equal(1, api.Faults.Attempts);
        });

        Assert.Equal("1 unused", await Fixture.ReadAuthorizationAsync(_authorization));
    }

    // Sunucu deadlock'u açıkça bildirir, yani sayaç artmadı; yanlış PIN yine de yeniden denenmez.
    [Fact]
    public async Task Deadlock_at_the_commit_of_a_wrong_pin_is_not_retried()
    {
        await Fixture.AddTriggerAsync(
            "CONSTRAINT TRIGGER test_fault AFTER INSERT ON audit_logs DEFERRABLE INITIALLY DEFERRED",
            "RAISE EXCEPTION 'test' USING ERRCODE = 'deadlock_detected'");

        await AssertUnavailableAsync(
            Fixture.ConfirmAsync(_payer, _authorization, WrongPin), isRecorded: false);

        Assert.Equal(1, Api.Faults.Attempts);
        Assert.Equal("0 unused", await Fixture.ReadAuthorizationAsync(_authorization));
    }

    // COMMIT hâlâ sürüyor olabilir; satırın görünmemesi geri alındığını kanıtlamaz.
    [Fact]
    public async Task Missing_row_after_an_unknown_first_commit_is_not_retried()
    {
        var key = PaymentFixture.NewKey();
        Api.Faults.Committing = () => throw DatabaseFaults.LostConnection();

        await AssertUnavailableAsync(Fixture.DepositAsync(_payer, "10", key), isRecorded: false);

        Assert.Equal(1, Api.Faults.Attempts);
        Assert.Equal(["Deposit Succeeded 2"], await Fixture.ReadTransactionsAsync(_payer));
        Api.Faults.Reset();
        Assert.Equal(HttpStatusCode.Created, (await Fixture.DepositAsync(_payer, "10", key)).StatusCode);
        Assert.Equal("60.00 2", await Fixture.ReadAccountAsync(_payer));
    }

    // Belirsiz COMMIT'ten sonra kalıcı durum da okunamaz.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Unknown_commit_is_a_503_when_the_stored_state_cannot_be_read(int lostCommit)
    {
        var key = PaymentFixture.NewKey();
        var commits = 0;
        Api.Faults.Committed = () =>
        {
            if (++commits == lostCommit)
            {
                Api.Faults.Opening = () => throw DatabaseFaults.LostConnection();
                throw DatabaseFaults.LostConnection();
            }

            return Task.CompletedTask;
        };

        var reference = await AssertUnavailableAsync(
            Fixture.DepositAsync(_payer, "10", key), isRecorded: lostCommit == 2);

        Assert.Equal(lostCommit, Api.Faults.Attempts);
        Api.Faults.Reset();
        var repeated = await Fixture.DepositAsync(_payer, "10", key);
        if (lostCommit == 2)
        {
            Assert.Equal(HttpStatusCode.Created, repeated.StatusCode);
            Assert.Equal(reference, (await repeated.ReadJsonAsync()).GetProperty("reference").GetString());
            Assert.Equal("60.00 2", await Fixture.ReadAccountAsync(_payer));
        }
        else
        {
            await repeated.AssertProblemAsync(HttpStatusCode.Conflict, "TRANSACTION_IN_PROGRESS");
            Assert.Equal("50.00 1", await Fixture.ReadAccountAsync(_payer));
        }
    }

    // Sırasıyla TX1'in komutunda ve COMMIT'inde, TX2'nin SaveChanges'inde (EF sarmalar) ve COMMIT'inde.
    [Theory]
    [InlineData("TRIGGER test_fault BEFORE INSERT ON transactions", false)]
    [InlineData(
        "CONSTRAINT TRIGGER test_fault AFTER INSERT ON transactions DEFERRABLE INITIALLY DEFERRED", false)]
    [InlineData("TRIGGER test_fault BEFORE INSERT ON ledger_entries", true)]
    [InlineData(
        "CONSTRAINT TRIGGER test_fault AFTER INSERT ON ledger_entries DEFERRABLE INITIALLY DEFERRED", true)]
    public async Task Deadlock_is_retried_twice(string trigger, bool isSecondTransaction)
    {
        foreach (var deadlocks in new[] { 2, 3 })
        {
            await Fixture.AddTriggerAsync(
                trigger,
                $"IF n <= {deadlocks} THEN RAISE EXCEPTION 'test' USING ERRCODE = 'deadlock_detected'; END IF");
            Api.Faults.Reset();

            var request = Fixture.ConfirmAsync(_payer, await Fixture.PrepareAsync(_payer, "10"));
            if (deadlocks == 2)
            {
                Assert.Equal(HttpStatusCode.Created, (await request).StatusCode);
                Assert.Equal(4, Api.Faults.Attempts);
            }
            else
            {
                await AssertUnavailableAsync(request, isSecondTransaction);
                Assert.Equal(isSecondTransaction ? 4 : 3, Api.Faults.Attempts);
            }

            await Fixture.RemoveTriggerAsync();
        }

        string[] failed = isSecondTransaction ? ["Withdrawal Pending 0"] : [];
        Assert.Equal(
            ["Deposit Succeeded 2", "Withdrawal Succeeded 2", .. failed],
            await Fixture.ReadTransactionsAsync(_payer));
        Assert.Equal("40.00 2", await Fixture.ReadAccountAsync(_payer));
    }

    [Fact]
    public async Task Lock_timeout_is_a_503_without_a_retry()
    {
        await using var api = await PaymentApi.StartAsync(
            Db.AppConnection, ("Payments:LockTimeoutMilliseconds", "200"));

        await using (var blocker = await Db.OpenAsync())
        {
            await blocker.ExecuteAsync(
                $"SELECT 1 FROM pin_credentials WHERE user_id = '{_payer.User.Id}' FOR NO KEY UPDATE");
            await AssertUnavailableAsync(
                Fixture.ConfirmAsync(_payer, _authorization, http: api.Http), isRecorded: false);
        }

        Assert.Equal(1, api.Faults.Attempts);
        await using (var blocker = await Db.OpenAsync())
        {
            await blocker.ExecuteAsync($"SELECT 1 FROM accounts WHERE id = '{_payer.AccountId}' FOR NO KEY UPDATE");
            await AssertUnavailableAsync(
                Fixture.ConfirmAsync(_payer, _authorization, http: api.Http), isRecorded: true);
        }

        Assert.Equal(3, api.Faults.Attempts);
        Assert.Contains($"SQLSTATE {PostgresErrorCodes.LockNotAvailable}", api.Log.Output);
        Assert.Equal(
            ["Deposit Succeeded 2", "Withdrawal Pending 0"], await Fixture.ReadTransactionsAsync(_payer));
    }

    // 55P03 sonrası istemci aynı yetkilendirmeyle tekrarlar; PIN sayılmadığı için para bir kez taşınır.
    [Fact]
    public async Task Request_repeated_after_a_lock_timeout_moves_the_money_once()
    {
        await using var api = await PaymentApi.StartAsync(
            Db.AppConnection, ("Payments:LockTimeoutMilliseconds", "200"));
        await using (var blocker = await Db.OpenAsync())
        {
            await blocker.ExecuteAsync(
                $"SELECT 1 FROM pin_credentials WHERE user_id = '{_payer.User.Id}' FOR NO KEY UPDATE");
            await AssertUnavailableAsync(
                Fixture.ConfirmAsync(_payer, _authorization, http: api.Http), isRecorded: false);
        }

        Assert.Equal("0 unused", await Fixture.ReadAuthorizationAsync(_authorization));
        Assert.Equal(["Deposit Succeeded 2"], await Fixture.ReadTransactionsAsync(_payer));
        var first = await Fixture.ConfirmAsync(_payer, _authorization, http: api.Http);
        var again = await Fixture.ConfirmAsync(_payer, _authorization, http: api.Http);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(Ct), await again.Content.ReadAsStringAsync(Ct));
        Assert.Equal(
            ["Deposit Succeeded 2", "Withdrawal Succeeded 2"], await Fixture.ReadTransactionsAsync(_payer));
        Assert.Equal("40.00 2", await Fixture.ReadAccountAsync(_payer));
    }

    // COMMIT sunucuda sürerken bağlantı kopar: kalıcı durum okunduğunda satır yoktur, sonra COMMIT kalıcı olur.
    // Yeniden denenmez; işlem Pending kalır ve recovery başarısız yapar.
    [Fact]
    public async Task Commit_that_shows_up_after_the_read_is_left_to_recovery()
    {
        var key = PaymentFixture.NewKey();
        await Fixture.AddTriggerAsync(
            "CONSTRAINT TRIGGER test_fault AFTER INSERT ON transactions DEFERRABLE INITIALLY DEFERRED",
            "PERFORM pg_advisory_xact_lock(42)");

        await WithLostCommitAnswersAsync(async api =>
        {
            await using (var blocker = await Db.OpenAsync())
            {
                await blocker.ExecuteAsync("SELECT pg_advisory_xact_lock(42)");
                await AssertUnavailableAsync(Fixture.DepositAsync(_payer, "10", key, api.Http), isRecorded: false);

                // COMMIT sunucuda hâlâ bekliyor, satır görünmez.
                await Fixture.WaitForBlockedAsync(1, 1);
                Assert.Equal(["Deposit Succeeded 2"], await Fixture.ReadTransactionsAsync(_payer));
                await blocker.ExecuteAsync("COMMIT");
            }

            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (await Db.QueryAsync($"SELECT 1 FROM transactions WHERE idempotency_key = '{key}'") is not ["1"])
            {
                Assert.True(DateTime.UtcNow < deadline, "The commit did not complete.");
                await Task.Delay(50, Ct);
            }

            Assert.Equal(1, api.Faults.Attempts);
        }, dropsAtCommit: true);

        // Aynı anahtarla tekrar kimsenin işlemine dokunmaz.
        var pending = await (await Fixture.DepositAsync(_payer, "10", key))
            .AssertProblemAsync(HttpStatusCode.Conflict, "TRANSACTION_IN_PROGRESS");
        var reference = pending.GetProperty("transactionReference").GetString()!;
        Assert.Equal("50.00 1", await Fixture.ReadAccountAsync(_payer));
        Api.Clock.Offset = TimeSpan.FromMinutes(3);
        // Sınıfın diğer testlerinden kalan Pending işlemler de sonuçlanır.
        Assert.NotEqual(0, await Api.Recovery.RecoverAsync(Ct));
        var failed = await (await Fixture.DepositAsync(_payer, "10", key))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "PROCESSING_TIMEOUT");
        Assert.Equal(reference, failed.GetProperty("transactionReference").GetString());
        Assert.Equal(
            ["Deposit Succeeded 2", "Deposit Failed PROCESSING_TIMEOUT 0"],
            await Fixture.ReadTransactionsAsync(_payer));
        Assert.Equal("50.00 1", await Fixture.ReadAccountAsync(_payer));
    }

    [Fact]
    public async Task Lock_timeout_does_not_stay_on_the_pooled_connection()
    {
        // Sıfırlama kapalı: yoksa Npgsql kalan ayarı da silerdi.
        var connection = new NpgsqlConnectionStringBuilder(Db.AppConnection)
        {
            Pooling = true,
            MaxPoolSize = 1,
            NoResetOnClose = true,
        };
        await using var api = await PaymentApi.StartAsync(connection.ConnectionString);
        var before = await ReadAsync();

        Assert.Equal(
            HttpStatusCode.Created, (await Fixture.DepositAsync(_payer, "10", http: api.Http)).StatusCode);

        Assert.Equal(before, await ReadAsync());
        Assert.EndsWith(" 0", before);

        async Task<string> ReadAsync()
        {
            await using var scope = api.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<PaySyncDbContext>().Database
                .SqlQueryRaw<string>(
                    "SELECT pg_backend_pid() || ' ' || current_setting('lock_timeout') AS \"Value\"")
                .SingleAsync(Ct);
        }
    }

    // Süre COMMIT sırasında dolar: ertelenmiş trigger, testin tuttuğu kilidi bekler.
    [Fact]
    public async Task Timeout_during_the_commit_does_not_fail_the_payment()
    {
        await using var api = await PaymentApi.StartAsync(
            Db.AppConnection, ("Payments:ProcessingTimeoutSeconds", "2"));
        await Fixture.AddTriggerAsync(
            "CONSTRAINT TRIGGER test_fault AFTER INSERT ON ledger_entries DEFERRABLE INITIALLY DEFERRED",
            "PERFORM pg_advisory_xact_lock(42)");
        var committing = 0;
        api.Faults.Committing = () =>
        {
            committing++;
            return Task.CompletedTask;
        };

        await using (var blocker = await Db.OpenAsync())
        {
            await blocker.ExecuteAsync("SELECT pg_advisory_xact_lock(42)");
            await AssertUnavailableAsync(
                Fixture.ConfirmAsync(_payer, _authorization, http: api.Http), isRecorded: true);
            // Bırakılan COMMIT de iptal olur; kilit daha önce bırakılsaydı başarılı olabilirdi.
            await Fixture.WaitForBlockedAsync(0, 0);
        }

        Assert.Equal((2, 2), (committing, api.Faults.Attempts));
        Assert.Equal(
            ["Deposit Succeeded 2", "Withdrawal Pending 0"], await Fixture.ReadTransactionsAsync(_payer));
        Assert.Equal("50.00 1", await Fixture.ReadAccountAsync(_payer));
    }

    // Takılan sunucuda ne TX2'nin iptali ne de kalıcı durumun okunması biter; cevap yine de gecikmez.
    [Fact]
    public async Task Hung_database_does_not_hold_the_answer_back()
    {
        var connection = new NpgsqlConnectionStringBuilder(Db.AppConnection);
        using var proxy = new FreezableProxy(connection.Host!, connection.Port);
        (connection.Host, connection.Port) = ("127.0.0.1", proxy.Port);
        await using var api = await PaymentApi.StartAsync(
            connection.ConnectionString,
            ("Payments:ProcessingTimeoutSeconds", "1"),
            ("Payments:CommandTimeoutSeconds", "2"));
        api.Faults.Executing = command =>
        {
            if (command.StartsWith("SELECT * FROM transactions WHERE id", StringComparison.Ordinal))
            {
                proxy.Freeze();
            }

            return Task.CompletedTask;
        };

        await AssertUnavailableAsync(
            Fixture.ConfirmAsync(_payer, _authorization, http: api.Http).WaitAsync(TimeSpan.FromSeconds(8), Ct),
            isRecorded: true);

        Assert.Equal(
            ["Deposit Succeeded 2", "Withdrawal Pending 0"], await Fixture.ReadTransactionsAsync(_payer));
    }

    [Fact]
    public async Task Processing_timeout_includes_the_retries()
    {
        await using var api = await PaymentApi.StartAsync(
            Db.AppConnection,
            ("Payments:DeadlockRetries", "5"),
            ("Payments:RetryDelayMilliseconds", "1000"));
        await Fixture.AddTriggerAsync(
            "TRIGGER test_fault BEFORE INSERT ON ledger_entries",
            "RAISE EXCEPTION 'test' USING ERRCODE = 'deadlock_detected'");
        var timers = api.Clock.HoldTimers();

        var request = Fixture.ConfirmAsync(_payer, _authorization, http: api.Http);
        var (attemptLimit, _) = await ReadLimitsAsync(timers);
        Assert.InRange((await ReadAsync(timers)).DueTime, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
        // TX2 tekrardan önce bekliyor. Çağıranın süresi dolmadığı için cevap ancak deneme bitince gelir.
        attemptLimit.Fire();

        await AssertUnavailableAsync(request.WaitAsync(TimeSpan.FromSeconds(10), Ct), isRecorded: true);
        Assert.Equal(2, api.Faults.Attempts);
    }

    [Fact]
    public async Task Failed_ledger_check_is_no_business_failure()
    {
        await Fixture.AddTriggerAsync(
            "CONSTRAINT TRIGGER test_fault AFTER INSERT ON ledger_entries DEFERRABLE INITIALLY DEFERRED",
            "RAISE EXCEPTION 'test' USING ERRCODE = 'check_violation', CONSTRAINT = 'check_transaction_posting'");

        var problem = await (await Fixture.ConfirmAsync(_payer, _authorization))
            .AssertProblemAsync(HttpStatusCode.InternalServerError, "INTERNAL_ERROR");

        Assert.NotEmpty(problem.GetProperty("transactionReference").GetString()!);
        Assert.Equal(2, Api.Faults.Attempts);
        Assert.Equal(
            ["Deposit Succeeded 2", "Withdrawal Pending 0"], await Fixture.ReadTransactionsAsync(_payer));
        Assert.Contains("SQLSTATE 23514, constraint check_transaction_posting", Api.Log.Output);
        Assert.Equal(1, Regex.Count(Api.Log.Output, "Critical LogUnexpected"));
    }

    // Veritabanı COMMIT'i reddeder, ama hata uygulamaya ancak süre dolup cevap verildikten sonra ulaşır.
    [Fact]
    public async Task Late_failed_ledger_check_is_logged_once()
    {
        await using var api = await PaymentApi.StartAsync(Db.AppConnection);
        await Fixture.AddTriggerAsync(
            "CONSTRAINT TRIGGER test_fault AFTER INSERT ON ledger_entries DEFERRABLE INITIALLY DEFERRED",
            "RAISE EXCEPTION 'test' USING ERRCODE = 'check_violation', CONSTRAINT = 'check_transaction_posting'");
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Faults.CommitFailed = () =>
        {
            failed.SetResult();
            return release.Task.WaitAsync(TimeSpan.FromSeconds(30));
        };
        var timers = api.Clock.HoldTimers();

        var request = Fixture.ConfirmAsync(_payer, _authorization, http: api.Http);
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        var (attemptLimit, callerLimit) = await ReadLimitsAsync(timers);
        attemptLimit.Fire();
        callerLimit.Fire();
        await AssertUnavailableAsync(request, isRecorded: true);
        Assert.DoesNotContain("Critical", api.Log.Output);
        release.SetResult();

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!api.Log.Output.Contains("Critical", StringComparison.Ordinal))
        {
            Assert.True(DateTime.UtcNow < deadline, "The late failure was not logged.");
            await Task.Delay(50, Ct);
        }

        Assert.Equal(1, Regex.Count(api.Log.Output, "Critical LogUnexpected"));
        Assert.Contains("SQLSTATE 23514, constraint check_transaction_posting", api.Log.Output);
        PaymentFixture.AssertLogHasNoSecrets(api.Log.Output);
        Assert.Equal(2, api.Faults.Attempts);
        Assert.Equal(
            ["Deposit Succeeded 2", "Withdrawal Pending 0"], await Fixture.ReadTransactionsAsync(_payer));
        Assert.Equal("50.00 1", await Fixture.ReadAccountAsync(_payer));
    }

    [Fact]
    public async Task Recovery_fails_only_old_payments_oldest_first_and_in_batches()
    {
        await using var api = await PaymentApi.StartAsync(
            Db.AppConnection, ("Payments:RecoveryBatchSize", "2"));
        while (await api.Recovery.RecoverAsync(Ct) > 0)
        {
            // Önceki testlerden kalanlar.
        }

        List<Guid> ids = [];
        foreach (var seconds in new[] { 100, 130, 150, 140 })
        {
            ids.Add(await Fixture.AddPendingAsync(
                TransactionType.Withdrawal, _payer.User.Id, _payer.AccountId, null, 10,
                age: TimeSpan.FromSeconds(seconds)));
        }

        Assert.Equal(2, await api.Recovery.RecoverAsync(Ct));
        Assert.Equal([ids[0], ids[1]], await ReadPendingAsync());
        Assert.Equal(1, await api.Recovery.RecoverAsync(Ct));
        Assert.Equal([ids[0]], await ReadPendingAsync());
        Assert.Equal(0, await api.Recovery.RecoverAsync(Ct));
        Assert.Equal(
            3, (await Fixture.ReadTransactionsAsync(_payer)).Count(t => t == "Withdrawal Failed PROCESSING_TIMEOUT 0"));

        async Task<IEnumerable<Guid>> ReadPendingAsync() => (await Db.QueryAsync(
            $"""
            SELECT id::text FROM transactions
            WHERE initiated_by_user_id = '{_payer.User.Id}' AND status = 'Pending' ORDER BY id
            """)).Select(Guid.Parse);
    }

    [Fact]
    public async Task Recovery_goes_on_after_an_error_and_stops_with_the_api()
    {
        var id = await Fixture.AddPendingAsync(
            TransactionType.Withdrawal, _payer.User.Id, _payer.AccountId, null, 10, age: TimeSpan.FromMinutes(10));
        var failures = 0;
        var failedTwice = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var api = await PaymentApi.StartAsync(
            Db.AppConnection, ("Payments:RecoveryIntervalSeconds", "1"));
        api.Faults.Executing = command =>
        {
            if (!command.Contains("SKIP LOCKED"))
            {
                return Task.CompletedTask;
            }

            if (++failures == 2)
            {
                api.Faults.Executing = null;
                failedTwice.SetResult();
            }

            throw DatabaseFaults.LostConnection();
        };
        await failedTwice.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (await Db.QueryAsync($"SELECT error_code FROM transactions WHERE id = '{id}'") is not ["PROCESSING_TIMEOUT"])
        {
            Assert.True(DateTime.UtcNow < deadline, "Recovery did not go on.");
            await Task.Delay(50, Ct);
        }

        Assert.Contains("Payment recovery failed (", api.Log.Output);

        // COMMIT'i kapanışta belirsiz kalan tur da worker'ı çökertmez.
        var committing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Faults.Committing = () =>
        {
            committing.TrySetResult();
            return lost.Task;
        };
        await committing.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        var stopping = api.Recovery.StopAsync(Ct);
        lost.SetException(DatabaseFaults.LostConnection());
        await stopping.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.True(api.Recovery.ExecuteTask!.IsCanceled);
    }

    private static Func<string, Task> FailOn(string text) =>
        command => command.Contains(text) ? throw DatabaseFaults.LostConnection() : Task.CompletedTask;

    private async Task WithLostCommitAnswersAsync(Func<PaymentApi, Task> test, bool dropsAtCommit = false)
    {
        var connection = new NpgsqlConnectionStringBuilder(Db.AppConnection);
        using var proxy = new FreezableProxy(connection.Host!, connection.Port)
        {
            LosesCommitAnswers = !dropsAtCommit,
            DropsAtCommit = dropsAtCommit,
        };
        (connection.Host, connection.Port) = ("127.0.0.1", proxy.Port);
        await using var api = await PaymentApi.StartAsync(connection.ConnectionString);
        await test(api);
        PaymentFixture.AssertLogHasNoSecrets(api.Log.Output);
    }

    // TX2 önce denemenin, sonra onu bekleyen çağıranın süresini başlatır.
    private static async Task<(HeldTimer Attempt, HeldTimer Caller)> ReadLimitsAsync(ChannelReader<HeldTimer> timers)
    {
        var (attempt, caller) = (await ReadAsync(timers), await ReadAsync(timers));
        // PaymentApi'deki ProcessingTimeoutSeconds.
        Assert.All([attempt, caller], t => Assert.Equal(TimeSpan.FromSeconds(60), t.DueTime));
        return (attempt, caller);
    }

    private static Task<HeldTimer> ReadAsync(ChannelReader<HeldTimer> timers) =>
        timers.ReadAsync(Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(20), Ct);

    private static async Task<string?> AssertUnavailableAsync(Task<HttpResponseMessage> request, bool isRecorded)
    {
        var problem = await (await request)
            .AssertProblemAsync(HttpStatusCode.ServiceUnavailable, "TEMPORARILY_UNAVAILABLE");
        Assert.Equal(isRecorded, problem.TryGetProperty("transactionReference", out var reference));
        return isRecorded ? reference.GetString() : null;
    }
}
