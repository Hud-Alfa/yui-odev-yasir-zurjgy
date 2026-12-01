using System.Net;
using System.Text.Json;
using PaySync.Domain.Payments;

namespace PaySync.IntegrationTests;

// E14, E15, E21, E33, E37. Sıra, bilinçli tutulan kilitlerle ve COMMIT'te bekletmeyle kurulur.
public sealed class PaymentConcurrencyTests(PaymentFixture fixture)
    : PaymentTest(fixture), IClassFixture<PaymentFixture>
{
    private const string Pin = PaymentFixture.Pin;
    private const string NewPin = PaymentFixture.WrongPin;

    private static readonly HttpStatusCode[] s_answers = [HttpStatusCode.Created, HttpStatusCode.UnprocessableEntity];
    private static readonly string[] s_businessErrors = ["ACCOUNT_PASSIVE", "CUSTOMER_NOT_ACTIVE"];

    [Fact]
    public async Task Transfer_holds_the_lower_account_while_it_waits_for_the_higher()
    {
        var (low, high) = await OrderedAsync();
        // Satırın fiziksel sırası id sırasından ayrılsın; ORDER BY kalkarsa kilit sırası tutmaz.
        await Db.ExecuteAsync($"UPDATE accounts SET balance = balance WHERE id = '{low.AccountId}'");
        var id = await Fixture.AddPendingAsync(
            TransactionType.Transfer, high.User.Id, high.AccountId, low.AccountId, 10);
        Task<Transaction> processing;
        await using (var blocker = await Db.OpenAsync())
        {
            await blocker.ExecuteAsync($"SELECT 1 FROM accounts WHERE id = '{high.AccountId}' FOR NO KEY UPDATE");
            processing = Api.ProcessAsync(id);
            await blocker.WaitForBlockedAsync();

            // Büyük id'li hesapta beklerken işlem, müşteri ve küçük id'li hesap zaten kilitli olmalı.
            await AssertLockedAsync("transactions", $"id = '{id}'");
            await AssertLockedAsync("customers", $"id = '{high.User.CustomerId}'");
            await AssertLockedAsync("accounts", $"id = '{low.AccountId}'");
            await blocker.ExecuteAsync("COMMIT");
        }

        Assert.Equal(TransactionStatus.Succeeded, (await processing).Status);
        Assert.Equal("40.00 2", await Fixture.ReadAccountAsync(high));
        Assert.Equal("60.00 2", await Fixture.ReadAccountAsync(low));
    }

    [Fact]
    public async Task Confirmation_holds_the_authorization_while_it_waits_for_the_pin()
    {
        var payer = await Fixture.AddPayerAsync(50);
        var authorization = await Fixture.PrepareAsync(payer, "10");
        Task<HttpResponseMessage> confirmation;
        await using (var blocker = await Db.OpenAsync())
        {
            await blocker.ExecuteAsync(
                $"SELECT 1 FROM pin_credentials WHERE user_id = '{payer.User.Id}' FOR NO KEY UPDATE");
            confirmation = Fixture.ConfirmAsync(payer, authorization);
            await blocker.WaitForBlockedAsync();

            await AssertLockedAsync("payment_authorizations", $"id = '{authorization.GetProperty("id")}'");
            await blocker.ExecuteAsync("COMMIT");
        }

        Assert.Equal(HttpStatusCode.Created, (await confirmation).StatusCode);
        Assert.Equal("40.00 2", await Fixture.ReadAccountAsync(payer));
    }

    // Uygulama ilk kilidini alır ve ikinci kilit sorgusundan önce bilinçli tutulur; karşı oturum (deadlock_timeout'u
    // uzun, yani yalnızca uygulamanın denetimi çalışır) uygulamanın kilidini ister. Uygulama bırakılınca son bekleyen
    // o olur ve deadlock'u PostgreSQL bulur; kurban uygulamadır ve TX baştan denenir.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deadlock_with_another_session_is_lost_by_the_application_and_retried(bool isSecondTransaction)
    {
        var (low, high) = await OrderedAsync();
        Task<HttpResponseMessage>? confirmation = null;
        Task<Transaction>? processing = null;
        string held;
        string wanted;
        string holdBefore;
        Action start;
        if (isSecondTransaction)
        {
            // Uygulama müşteriyi paylaşımlı kilitler, hesapları sorgulamadan önce tutulur; karşı oturum hesabı tutup
            // müşteriyi ister.
            var id = await Fixture.AddPendingAsync(
                TransactionType.Transfer, high.User.Id, high.AccountId, low.AccountId, 10);
            (held, wanted) = (
                $"accounts WHERE id = '{high.AccountId}'",
                $"customers WHERE id = '{high.User.CustomerId}'");
            holdBefore = "FROM accounts WHERE id = ANY";
            start = () => processing = Api.ProcessAsync(id);
        }
        else
        {
            // Uygulama yetkilendirmeyi kilitler, PIN sorgusundan önce tutulur; karşı oturum PIN'i tutup
            // yetkilendirmeyi ister.
            var authorization = await Fixture.PrepareAsync(high, "10");
            (held, wanted) = (
                $"pin_credentials WHERE user_id = '{high.User.Id}'",
                $"payment_authorizations WHERE id = '{authorization.GetProperty("id")}'");
            holdBefore = "FROM pin_credentials WHERE user_id";
            start = () => confirmation = Fixture.ConfirmAsync(high, authorization);
        }

        Api.Faults.Reset();
        var (reached, release) = HoldExecuting(holdBefore);
        await using (var counter = await Db.OpenAdminAsync())
        {
            await counter.ExecuteAsync("SET LOCAL deadlock_timeout = '1h'");
            await counter.ExecuteAsync($"SELECT 1 FROM {held} FOR NO KEY UPDATE");
            var counterPid = Assert.Single(await counter.QueryAsync("SELECT pg_backend_pid()"));
            start();
            await reached;

            // Karşı oturum uygulamanın tuttuğu kaynağı bekler; uygulama ikinci kilidi henüz istemedi.
            var opposite = counter.ExecuteAsync($"SELECT 1 FROM {wanted} FOR NO KEY UPDATE");
            await WaitForBlockedByApplicationAsync(counterPid);
            release.SetResult();

            // Karşı oturum kurban olsaydı burada 40P01 ile patlardı; uygulama kurban oldu ve karşı oturum geçti.
            await opposite.WaitAsync(TimeSpan.FromSeconds(30), Ct);

            // Uygulama baştan başlayıp karşı oturumun kilidini bekliyor.
            await Fixture.WaitForBlockedAsync(1);
            Assert.Equal(2, Api.Faults.Attempts);
            await counter.ExecuteAsync("COMMIT");
        }

        if (isSecondTransaction)
        {
            Assert.Equal(
                TransactionStatus.Succeeded, (await processing!.WaitAsync(TimeSpan.FromSeconds(30), Ct)).Status);
            Assert.Equal(2, Api.Faults.Attempts);
            Assert.Equal(["Deposit Succeeded 2", "Transfer Succeeded 2"], await Fixture.ReadTransactionsAsync(high));
            Assert.Equal(["Deposit Succeeded 2"], await Fixture.ReadTransactionsAsync(low));
        }
        else
        {
            Assert.Equal(
                HttpStatusCode.Created, (await confirmation!.WaitAsync(TimeSpan.FromSeconds(30), Ct)).StatusCode);
            // TX1 iki, TX2 bir deneme.
            Assert.Equal(3, Api.Faults.Attempts);
            Assert.Equal(
                ["Deposit Succeeded 2", "Withdrawal Succeeded 2"], await Fixture.ReadTransactionsAsync(high));
            Assert.Equal(["Deposit Succeeded 2"], await Fixture.ReadTransactionsAsync(low));
        }

        Assert.Equal("40.00 2", await Fixture.ReadAccountAsync(high));
        Assert.Equal(isSecondTransaction ? "60.00 2" : "50.00 1", await Fixture.ReadAccountAsync(low));
        await Fixture.ReconcileAsync();
    }

    // E33 karma akış: iki yönde transfer, yükleme, çekme, askıya alma ve pasifleştirme birlikte; hiçbiri
    // takılmaz, hiçbiri deadlock tekrarına düşmez, kalıcı durum tutarlıdır.
    [Fact]
    public async Task Mixed_flows_finish_without_a_retry_or_an_endless_wait()
    {
        var a = await Fixture.AddPayerAsync(1000);
        var b = await Fixture.AddPayerAsync(1000);
        var d = await Fixture.AddPayerAsync(1000);
        var admin = await Db.AddTokenAsync(await Db.AddAdminAsync());
        List<Guid> ids = [];
        for (var i = 0; i < 20; i++)
        {
            ids.Add(await Fixture.AddPendingAsync(TransactionType.Transfer, a.User.Id, a.AccountId, b.AccountId, 3));
            ids.Add(await Fixture.AddPendingAsync(TransactionType.Transfer, b.User.Id, b.AccountId, a.AccountId, 2));
        }

        for (var i = 0; i < 6; i++)
        {
            ids.Add(await Fixture.AddPendingAsync(TransactionType.Withdrawal, a.User.Id, a.AccountId, null, 1));
            ids.Add(await Fixture.AddPendingAsync(TransactionType.Transfer, d.User.Id, d.AccountId, a.AccountId, 5));
            ids.Add(await Fixture.AddPendingAsync(TransactionType.Transfer, a.User.Id, a.AccountId, d.AccountId, 4));
        }

        List<JsonElement> authorizations = [];
        for (var i = 0; i < 4; i++)
        {
            authorizations.Add(await Fixture.PrepareAsync(a, "10"));
        }

        Api.Faults.Reset();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var processing = ids.Select(id => Run(async () => await Api.ProcessAsync(id))).ToList();
        List<Task<HttpResponseMessage>> requests = [];
        for (var i = 0; i < 5; i++)
        {
            requests.Add(Run(() => Fixture.DepositAsync(a, "10")));
            requests.Add(Run(() => Fixture.DepositAsync(b, "10")));
        }

        requests.AddRange(authorizations.Select(x => Run(() => Fixture.ConfirmAsync(a, x))));
        var suspension = Run(() => Api.Http.SendAsync(
            HttpMethod.Post, $"/api/v1/customers/{d.User.CustomerId}/suspend", admin, new { reason = "Because" }));
        var passivation = Run(() => Api.Http.SendAsync(
            HttpMethod.Patch, $"/api/v1/accounts/{b.AccountId}/status", admin,
            new { status = "Passive", reason = "Because" }));

        gate.SetResult();
        await Task.WhenAll(processing).WaitAsync(TimeSpan.FromSeconds(90), Ct);
        var responses = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(90), Ct);

        Assert.Equal(HttpStatusCode.OK, (await suspension).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await passivation).StatusCode);
        Assert.All(responses, r => Assert.Contains(r.StatusCode, s_answers));
        // Hiçbir kilit sırası ihlali yok: her TX bir kez denendi (TX2'ler + yüklemeler ve onaylar için TX1 + TX2).
        Assert.Equal(ids.Count + (2 * 10) + (2 * 4), Api.Faults.Attempts);
        // Sınıftaki diğer testlerin satırları sayılmaz.
        var users = $"'{a.User.Id}', '{b.User.Id}', '{d.User.Id}'";
        Assert.Empty(await Db.QueryAsync(
            $"SELECT id::text FROM transactions WHERE status = 'Pending' AND initiated_by_user_id IN ({users})"));
        var codes = await Db.QueryAsync(
            $"""
            SELECT DISTINCT error_code FROM transactions
            WHERE status = 'Failed' AND initiated_by_user_id IN ({users}) ORDER BY 1
            """);
        Assert.All(codes, c => Assert.Contains(c, s_businessErrors));
        Assert.Equal(["Suspended"], await Db.QueryAsync($"SELECT status FROM customers WHERE id = '{d.User.CustomerId}'"));
        Assert.Equal(["Passive"], await Db.QueryAsync($"SELECT status FROM accounts WHERE id = '{b.AccountId}'"));
        // Transferler toplamı değiştirmez; bakiyeler yalnızca başarılı yükleme ve çekmeyle oynar.
        Assert.Equal(
            ["true"],
            await Db.QueryAsync(
                $"""
                SELECT ((SELECT sum(balance) FROM accounts WHERE customer_id IN (
                        '{a.User.CustomerId}', '{b.User.CustomerId}', '{d.User.CustomerId}')) = (
                    SELECT coalesce(sum(CASE type WHEN 'Deposit' THEN amount WHEN 'Withdrawal' THEN -amount ELSE 0 END), 0)
                    FROM transactions WHERE status = 'Succeeded' AND initiated_by_user_id IN ({users})))::text
                """));
        await Fixture.WaitForBlockedAsync(0, 0);

        async Task<T> Run<T>(Func<Task<T>> work)
        {
            await gate.Task;
            return await work();
        }
    }

    // E14: askıya alma ile başlatanın para işlemi iki geçerli sıradan birinde biter; askıdan sonra para taşınmaz.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Suspension_and_a_payment_of_the_same_customer_end_in_one_of_two_valid_orders(bool paymentFirst)
    {
        var payer = await Fixture.AddPayerAsync(50);
        var admin = await Db.AddTokenAsync(await Db.AddAdminAsync());
        var id = await Fixture.AddPendingAsync(
            TransactionType.Withdrawal, payer.User.Id, payer.AccountId, null, 10);
        var (reached, release) = HoldCommit();
        Task<Transaction> payment;
        Task<HttpResponseMessage> suspension;
        if (paymentFirst)
        {
            payment = Api.ProcessAsync(id);
            await reached;
            suspension = SuspendAsync(payer, admin);
        }
        else
        {
            suspension = SuspendAsync(payer, admin);
            await reached;
            payment = Api.ProcessAsync(id);
        }

        await Fixture.WaitForBlockedAsync(1);
        release.SetResult();

        Assert.Equal(HttpStatusCode.OK, (await suspension).StatusCode);
        var processed = await payment;
        Assert.Equal(
            paymentFirst ? (TransactionStatus.Succeeded, (string?)null) : (TransactionStatus.Failed, "CUSTOMER_NOT_ACTIVE"),
            (processed.Status, processed.ErrorCode));
        Assert.Equal(
            ["Deposit Succeeded 2", paymentFirst ? "Withdrawal Succeeded 2" : "Withdrawal Failed CUSTOMER_NOT_ACTIVE 0"],
            await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal(paymentFirst ? "40.00 2" : "50.00 1", await Fixture.ReadAccountAsync(payer));

        // Askıdan sonra para taşınmaz.
        var later = await Fixture.AddPendingAsync(
            TransactionType.Withdrawal, payer.User.Id, payer.AccountId, null, 10);
        Assert.Equal("CUSTOMER_NOT_ACTIVE", (await Api.ProcessAsync(later)).ErrorCode);
        Assert.Equal(paymentFirst ? "40.00 2" : "50.00 1", await Fixture.ReadAccountAsync(payer));
    }

    // E15: yoğun işlemler müşteriyi paylaşımlı kilitte tutarken askıya alma bekler ve hepsinden sonra gelir;
    // askıdaki alıcıya transfer yine başarılı olur.
    [Fact]
    public async Task Suspension_waits_for_the_dense_payments_of_the_customer_and_a_suspended_recipient_still_receives()
    {
        var payer = await Fixture.AddPayerAsync(100);
        var other = await Fixture.AddPayerAsync(50);
        var admin = await Db.AddTokenAsync(await Db.AddAdminAsync());
        List<Guid> ids = [];
        for (var i = 0; i < 20; i++)
        {
            ids.Add(await Fixture.AddPendingAsync(
                TransactionType.Withdrawal, payer.User.Id, payer.AccountId, null, 1));
        }

        Task<Transaction[]> running;
        Task<HttpResponseMessage> suspension;
        await using (var blocker = await Db.OpenAsync())
        {
            await blocker.ExecuteAsync($"SELECT 1 FROM accounts WHERE id = '{payer.AccountId}' FOR NO KEY UPDATE");
            running = Task.WhenAll(ids.Select(id => Task.Run(() => Api.ProcessAsync(id), Ct)));
            await Fixture.WaitForBlockedAsync(20, 20);
            suspension = SuspendAsync(payer, admin);
            await Fixture.WaitForBlockedAsync(21, 21);
            await blocker.ExecuteAsync("COMMIT");
        }

        Assert.All(
            await running.WaitAsync(TimeSpan.FromSeconds(60), Ct),
            t => Assert.Equal(TransactionStatus.Succeeded, t.Status));
        Assert.Equal(HttpStatusCode.OK, (await suspension.WaitAsync(TimeSpan.FromSeconds(60), Ct)).StatusCode);
        Assert.Equal("80.00 21", await Fixture.ReadAccountAsync(payer));

        // Askıdan sonra çıkış başarısız, askıdaki alıcıya giriş başarılı.
        List<Guid> later = [];
        for (var i = 0; i < 5; i++)
        {
            later.Add(await Fixture.AddPendingAsync(
                TransactionType.Withdrawal, payer.User.Id, payer.AccountId, null, 1));
        }

        foreach (var id in later)
        {
            Assert.Equal("CUSTOMER_NOT_ACTIVE", (await Api.ProcessAsync(id)).ErrorCode);
        }

        var transfer = await Fixture.ConfirmAsync(other, await Fixture.PrepareAsync(other, "10", payer));
        Assert.Equal(HttpStatusCode.Created, transfer.StatusCode);
        Assert.Equal("90.00 22", await Fixture.ReadAccountAsync(payer));
        Assert.Equal("40.00 2", await Fixture.ReadAccountAsync(other));
        await Fixture.WaitForBlockedAsync(0, 0);
    }

    // E37: limit değişikliği ile TX2 yarışı; müşteri satırındaki kilit sırayı belirler.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Limit_change_and_the_second_transaction_end_in_one_of_two_valid_orders(bool paymentFirst)
    {
        var payer = await Fixture.AddPayerAsync(100);
        var id = await Fixture.AddPendingAsync(
            TransactionType.Withdrawal, payer.User.Id, payer.AccountId, null, 30);
        var (reached, release) = HoldCommit();
        Task<Transaction> payment;
        Task<HttpResponseMessage> change;
        if (paymentFirst)
        {
            payment = Api.ProcessAsync(id);
            await reached;
            change = ChangeLimitAsync(payer);
        }
        else
        {
            change = ChangeLimitAsync(payer);
            await reached;
            payment = Api.ProcessAsync(id);
        }

        await Fixture.WaitForBlockedAsync(1);
        release.SetResult();

        Assert.Equal(HttpStatusCode.OK, (await change).StatusCode);
        var processed = await payment;
        Assert.Equal(
            paymentFirst
                ? (TransactionStatus.Succeeded, (string?)null)
                : (TransactionStatus.Failed, "TRANSACTION_LIMIT_EXCEEDED"),
            (processed.Status, processed.ErrorCode));
        Assert.Equal(
            ["Deposit Succeeded 2", paymentFirst ? "Withdrawal Succeeded 2" : "Withdrawal Failed TRANSACTION_LIMIT_EXCEEDED 0"],
            await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal(paymentFirst ? "70.00 2" : "100.00 1", await Fixture.ReadAccountAsync(payer));
        Assert.Equal(
            ["10.00"], await Db.QueryAsync($"SELECT transaction_limit FROM customers WHERE id = '{payer.User.CustomerId}'"));
    }

    // E21/E36: PIN değişimi ile onay yarışı. PIN önce değişirse eski yetkilendirme geçmez ve sayaç değişmez;
    // onay önce biterse para bir kez taşınır ve yeni PIN geçerlidir.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pin_change_and_a_confirmation_end_in_one_of_two_valid_orders(bool pinFirst)
    {
        var payer = await Fixture.AddPayerAsync(50);
        var authorization = await Fixture.PrepareAsync(payer, "10");
        Assert.Equal(HttpStatusCode.Accepted, (await Api.Http.RequestPinCodeAsync(payer.Token)).StatusCode);
        var code = (await Fixture.Emails.TakeAsync(payer.User.Email!)).Code;
        var (reached, release) = pinFirst ? HoldExecuting("UPDATE pin_credentials") : HoldCommit();
        Task<HttpResponseMessage> set;
        Task<HttpResponseMessage> confirmation;
        if (pinFirst)
        {
            set = Api.Http.SetPinAsync(payer.Token, code, NewPin);
            await reached;
            confirmation = Fixture.ConfirmAsync(payer, authorization);
        }
        else
        {
            confirmation = Fixture.ConfirmAsync(payer, authorization);
            await reached;
            set = Api.Http.SetPinAsync(payer.Token, code, NewPin);
        }

        await Fixture.WaitForBlockedAsync(1);
        release.SetResult();

        Assert.Equal(HttpStatusCode.NoContent, (await set).StatusCode);
        if (pinFirst)
        {
            await (await confirmation).AssertProblemAsync(
                HttpStatusCode.UnprocessableEntity, "AUTHORIZATION_EXPIRED");
            Assert.Equal("0 unused", await Fixture.ReadAuthorizationAsync(authorization));
            Assert.Equal(["Deposit Succeeded 2"], await Fixture.ReadTransactionsAsync(payer));
            Assert.Equal("50.00 1", await Fixture.ReadAccountAsync(payer));
        }
        else
        {
            Assert.Equal(HttpStatusCode.Created, (await confirmation).StatusCode);
            Assert.Equal("0 used", await Fixture.ReadAuthorizationAsync(authorization));
            Assert.Equal(
                ["Deposit Succeeded 2", "Withdrawal Succeeded 2"], await Fixture.ReadTransactionsAsync(payer));
            Assert.Equal("40.00 2", await Fixture.ReadAccountAsync(payer));
        }

        // Yeni PIN ile yeni yetkilendirme geçer; eski PIN artık yanlıştır.
        await (await Fixture.ConfirmAsync(payer, await Fixture.PrepareAsync(payer, "10"), Pin))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "PIN_INCORRECT");
        Assert.Equal(
            HttpStatusCode.Created,
            (await Fixture.ConfirmAsync(payer, await Fixture.PrepareAsync(payer, "10"), NewPin)).StatusCode);
        Assert.Equal(pinFirst ? "40.00 2" : "30.00 3", await Fixture.ReadAccountAsync(payer));
    }

    // E33/E23: COMMIT, ertelenmiş trigger'ın kilidinde beklerken sunucu bağlantıyı sonlandırır (57P01); COMMIT
    // belirsizdir, yeniden denenmez, kalıcı durum okunur. Sonlandırılan pid test gövdesinde doğrulanır.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Connection_terminated_by_the_server_at_the_commit_is_not_retried(bool isSecondTransaction)
    {
        var payer = await Fixture.AddPayerAsync(50);
        var authorization = await Fixture.PrepareAsync(payer, "10");
        // TX1'de yalnızca işlem satırı, TX2'de yalnızca defter satırı eklenir; kilit tam hedef COMMIT'te beklenir.
        await Fixture.AddTriggerAsync(
            $"CONSTRAINT TRIGGER test_fault AFTER INSERT ON {(isSecondTransaction ? "ledger_entries" : "transactions")} "
            + "DEFERRABLE INITIALLY DEFERRED",
            "PERFORM pg_advisory_xact_lock(4301)");
        Api.Faults.Reset();
        var logStart = Api.Log.Output.Length;
        Task<HttpResponseMessage> request;
        await using (var blocker = await Db.OpenAdminAsync())
        {
            await blocker.ExecuteAsync("SELECT pg_advisory_xact_lock(4301)");
            request = Fixture.ConfirmAsync(payer, authorization);
            var pid = await WaitForCommitInTriggerAsync();

            Assert.Equal(["True"], await QueryAdminAsync($"SELECT pg_terminate_backend({pid})"));
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (await QueryAdminAsync($"SELECT count(*) FROM pg_stat_activity WHERE pid = {pid}") is not ["0"])
            {
                Assert.True(DateTime.UtcNow < deadline, "The session did not end.");
                await Task.Delay(50, Ct);
            }
        }

        var response = await request.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var problem = await response.AssertProblemAsync(
            HttpStatusCode.ServiceUnavailable, "TEMPORARILY_UNAVAILABLE");
        Assert.Equal(isSecondTransaction, problem.TryGetProperty("transactionReference", out _));
        Assert.Equal(isSecondTransaction ? 2 : 1, Api.Faults.Attempts);
        Assert.Matches(
            @"hit a temporary failure \(CommitUnknownException.*SQLSTATE 57P01\)", Api.Log.Output[logStart..]);
        Assert.Equal("0 " + (isSecondTransaction ? "used" : "unused"), await Fixture.ReadAuthorizationAsync(authorization));
        Assert.Equal("50.00 1", await Fixture.ReadAccountAsync(payer));
        string[] pending = isSecondTransaction ? ["Withdrawal Pending 0"] : [];
        Assert.Equal(["Deposit Succeeded 2", .. pending], await Fixture.ReadTransactionsAsync(payer));

        Api.Faults.Reset();
        if (isSecondTransaction)
        {
            // Para taşıma işi recovery'ye kalır.
            Api.Clock.Offset = TimeSpan.FromMinutes(3);
            Assert.NotEqual(0, await Api.Recovery.RecoverAsync(Ct));
            await (await Fixture.ConfirmAsync(payer, authorization))
                .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "PROCESSING_TIMEOUT");
            Assert.Equal("50.00 1", await Fixture.ReadAccountAsync(payer));
            Assert.Equal(["Deposit Succeeded 2", "Withdrawal Failed PROCESSING_TIMEOUT 0"],
                await Fixture.ReadTransactionsAsync(payer));
        }
        else
        {
            Assert.Equal(HttpStatusCode.Created, (await Fixture.ConfirmAsync(payer, authorization)).StatusCode);
            Assert.Equal("40.00 2", await Fixture.ReadAccountAsync(payer));
            Assert.Equal(
                ["Deposit Succeeded 2", "Withdrawal Succeeded 2"], await Fixture.ReadTransactionsAsync(payer));
        }
    }

    private async Task<(Payer Low, Payer High)> OrderedAsync()
    {
        var first = await Fixture.AddPayerAsync(50);
        var second = await Fixture.AddPayerAsync(50);
        // uuid sıralamasını .NET değil PostgreSQL belirler.
        var low = Assert.Single(await Db.QueryAsync(
            $"SELECT id::text FROM accounts WHERE id IN ('{first.AccountId}', '{second.AccountId}') ORDER BY id LIMIT 1"));
        return low == $"{first.AccountId}" ? (first, second) : (second, first);
    }

    private async Task AssertLockedAsync(string table, string condition)
    {
        await using var session = await Db.OpenAsync();
        var error = await session.FailsAsync($"SELECT 1 FROM {table} WHERE {condition} FOR NO KEY UPDATE NOWAIT");
        Assert.Equal(Npgsql.PostgresErrorCodes.LockNotAvailable, error.SqlState);
    }

    private Task<HttpResponseMessage> SuspendAsync(Payer payer, string admin) => Api.Http.SendAsync(
        HttpMethod.Post, $"/api/v1/customers/{payer.User.CustomerId}/suspend", admin, new { reason = "Because" });

    private Task<HttpResponseMessage> ChangeLimitAsync(Payer payer) => Api.Http.SendAsync(
        HttpMethod.Put, "/api/v1/me/transaction-limit", payer.Token, new { amount = "10", pin = Pin });

    // Bir sonraki COMMIT'te (tek seferlik) bekletir.
    private (Task Reached, TaskCompletionSource Release) HoldCommit()
    {
        var (reached, release) = NewGate();
        Api.Faults.Committing = () =>
        {
            Api.Faults.Committing = null;
            reached.TrySetResult();
            return release.Task.WaitAsync(TimeSpan.FromSeconds(30));
        };
        return (reached.Task.WaitAsync(TimeSpan.FromSeconds(20)), release);
    }

    // Metni içeren ilk komutta (tek seferlik) bekletir; kilitler o ana kadar alınmıştır.
    private (Task Reached, TaskCompletionSource Release) HoldExecuting(string text)
    {
        var (reached, release) = NewGate();
        Api.Faults.Executing = command =>
        {
            if (!command.Contains(text, StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            Api.Faults.Executing = null;
            reached.TrySetResult();
            return release.Task.WaitAsync(TimeSpan.FromSeconds(30));
        };
        return (reached.Task.WaitAsync(TimeSpan.FromSeconds(20)), release);
    }

    private static (TaskCompletionSource Reached, TaskCompletionSource Release) NewGate() =>
        (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    private async Task<List<string>> QueryAdminAsync(string sql)
    {
        await using var session = await Db.OpenAdminAsync();
        return await session.QueryAsync(sql);
    }

    private async Task WaitForBlockedByApplicationAsync(string pid)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (await QueryAdminAsync(
            $"""
            SELECT count(*) FROM pg_stat_activity b
            WHERE b.usename = 'paysync_app' AND b.pid = ANY (pg_blocking_pids({pid}))
            """) is not ["1"])
        {
            Assert.True(DateTime.UtcNow < deadline, "The other session does not wait for the application.");
            await Task.Delay(50, Ct);
        }
    }

    // Uygulamanın COMMIT'i gerçekten çalışıyor ve trigger'ın advisory kilidini bekliyor; bekleyen pid'i döner.
    private async Task<string> WaitForCommitInTriggerAsync()
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (true)
        {
            if (await QueryAdminAsync(
                """
                SELECT a.pid FROM pg_stat_activity a JOIN pg_locks l ON l.pid = a.pid
                WHERE a.datname = current_database() AND a.usename = 'paysync_app' AND a.state = 'active'
                    AND a.query ~* '^\s*commit' AND l.locktype = 'advisory' AND NOT l.granted
                """) is [var pid])
            {
                return pid;
            }

            Assert.True(DateTime.UtcNow < deadline, "The commit does not wait in the trigger.");
            await Task.Delay(50, Ct);
        }
    }
}
