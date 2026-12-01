using System.Net;
using PaySync.Domain.Payments;

namespace PaySync.IntegrationTests;

// Yarışlar bariyer veya bilinçli kilitle kurulur.
public sealed class PaymentRaceTests(PaymentFixture fixture) : PaymentTest(fixture), IClassFixture<PaymentFixture>
{
    [Fact]
    public async Task Hundred_withdrawals_take_only_the_money_that_is_there()
    {
        var payer = await Fixture.AddPayerAsync(500);
        List<Guid> ids = [];
        for (var i = 0; i < 100; i++)
        {
            ids.Add(await Fixture.AddPendingAsync(
                TransactionType.Withdrawal, payer.User.Id, payer.AccountId, null, 10));
        }

        var processed = await ProcessTogetherAsync(payer, ids);

        Assert.Equal(50, processed.Count(t => t.Status == TransactionStatus.Succeeded));
        Assert.Equal(50, processed.Count(t => t.ErrorCode == "INSUFFICIENT_FUNDS"));
        Assert.Equal("0.00 51", await Fixture.ReadAccountAsync(payer));
    }

    [Fact]
    public async Task Opposite_transfers_do_not_deadlock_or_change_the_total()
    {
        var first = await Fixture.AddPayerAsync(1000);
        var second = await Fixture.AddPayerAsync(1000);
        List<Guid> ids = [];
        for (var i = 0; i < 25; i++)
        {
            ids.Add(await Fixture.AddPendingAsync(
                TransactionType.Transfer, first.User.Id, first.AccountId, second.AccountId, 3));
            ids.Add(await Fixture.AddPendingAsync(
                TransactionType.Transfer, second.User.Id, second.AccountId, first.AccountId, 2));
        }

        Api.Faults.Reset();
        var processed = await ProcessTogetherAsync(first, ids);

        Assert.All(processed, t => Assert.Equal(TransactionStatus.Succeeded, t.Status));
        Assert.Equal("975.00 51", await Fixture.ReadAccountAsync(first));
        Assert.Equal("1025.00 51", await Fixture.ReadAccountAsync(second));
        // Deadlock olsaydı tekrar edilirdi.
        Assert.Equal(ids.Count, Api.Faults.Attempts);
    }

    [Fact]
    public async Task Same_deposit_sent_together_is_made_once()
    {
        var payer = await Fixture.AddPayerAsync();
        var key = PaymentFixture.NewKey();
        Api.Faults.HoldUntilAllExecute("INSERT INTO transactions", 20);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 20).Select(_ => Fixture.DepositAsync(payer, "10", key)));

        await AssertMadeOnceAsync(responses, await Fixture.DepositAsync(payer, "10", key));
        Assert.Equal(["Deposit Succeeded 2"], await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal("10.00 1", await Fixture.ReadAccountAsync(payer));
    }

    [Fact]
    public async Task Same_confirmation_sent_together_is_made_once()
    {
        var payer = await Fixture.AddPayerAsync(50);
        var authorization = await Fixture.PrepareAsync(payer, "10");
        Api.Faults.HoldUntilAllExecute("FROM payment_authorizations WHERE id", 20);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 20).Select(_ => Fixture.ConfirmAsync(payer, authorization)));

        await AssertMadeOnceAsync(responses, await Fixture.ConfirmAsync(payer, authorization));
        Assert.Equal(
            ["Deposit Succeeded 2", "Withdrawal Succeeded 2"], await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal("40.00 2", await Fixture.ReadAccountAsync(payer));
    }

    [Fact]
    public async Task Transaction_is_posted_once_however_often_it_is_processed()
    {
        var payer = await Fixture.AddPayerAsync(50);
        var id = await Fixture.AddPendingAsync(
            TransactionType.Withdrawal, payer.User.Id, payer.AccountId, null, 10);

        var processed = await ProcessTogetherAsync(payer, [.. Enumerable.Repeat(id, 10)]);
        var again = await Api.ProcessAsync(id);

        Assert.All(processed, t => Assert.Equal(
            (TransactionStatus.Succeeded, again.CompletedAt), (t.Status, t.CompletedAt)));
        Assert.Equal("40.00 2", await Fixture.ReadAccountAsync(payer));
    }

    [Fact]
    public async Task Transfer_after_the_account_became_passive_fails()
    {
        var payer = await Fixture.AddPayerAsync(50);
        var recipient = await Fixture.AddPayerAsync();
        var authorization = await Fixture.PrepareAsync(payer, "10", recipient);
        Task<HttpResponseMessage> transfer;
        await using (var blocker = await Db.OpenAsync())
        {
            await blocker.ExecuteAsync(
                $"UPDATE accounts SET status = 'Passive' WHERE id = '{payer.AccountId}'");
            transfer = Fixture.ConfirmAsync(payer, authorization);
            await blocker.WaitForBlockedAsync();
            await blocker.ExecuteAsync("COMMIT");
        }

        await (await transfer).AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "ACCOUNT_PASSIVE");
        Assert.Equal(
            ["Deposit Succeeded 2", "Transfer Failed ACCOUNT_PASSIVE 0"], await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal("50.00 1", await Fixture.ReadAccountAsync(payer));
        Assert.Equal("0.00 0", await Fixture.ReadAccountAsync(recipient));
    }

    [Fact]
    public async Task Account_becomes_passive_only_after_the_running_transfer()
    {
        var payer = await Fixture.AddPayerAsync(50);
        var recipient = await Fixture.AddPayerAsync();
        var id = await Fixture.AddPendingAsync(
            TransactionType.Withdrawal, payer.User.Id, payer.AccountId, null, 10);
        var transferId = await Fixture.AddPendingAsync(
            TransactionType.Transfer, payer.User.Id, payer.AccountId, recipient.AccountId, 10);
        var admin = await Db.AddTokenAsync(await Db.AddAdminAsync());
        var locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // TX2 hesap kilitleriyle COMMIT'ten hemen önce bekler.
        Api.Faults.Committing = () =>
        {
            Api.Faults.Committing = null;
            locked.SetResult();
            return release.Task.WaitAsync(TimeSpan.FromSeconds(30));
        };
        var transfer = Api.ProcessAsync(transferId);
        await locked.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        var passive = Api.Http.SendAsync(
            HttpMethod.Patch, $"/api/v1/accounts/{payer.AccountId}/status", admin,
            new { status = "Passive", reason = "Because" });
        await Fixture.WaitForBlockedAsync(1);
        release.SetResult();

        Assert.Equal(TransactionStatus.Succeeded, (await transfer).Status);
        Assert.Equal(HttpStatusCode.OK, (await passive).StatusCode);
        Assert.Equal("ACCOUNT_PASSIVE", (await Api.ProcessAsync(id)).ErrorCode);
        Assert.Equal(
            ["Deposit Succeeded 2", "Withdrawal Failed ACCOUNT_PASSIVE 0", "Transfer Succeeded 2"],
            await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal("40.00 2", await Fixture.ReadAccountAsync(payer));
        Assert.Equal("10.00 1", await Fixture.ReadAccountAsync(recipient));
    }

    [Fact]
    public async Task Recovery_skips_a_payment_that_is_being_processed()
    {
        var payer = await Fixture.AddPayerAsync(50);
        var id = await Fixture.AddPendingAsync(
            TransactionType.Withdrawal, payer.User.Id, payer.AccountId, null, 10, age: TimeSpan.FromMinutes(10));
        Task<Transaction> processing;
        await using (var blocker = await Db.OpenAsync())
        {
            await blocker.ExecuteAsync($"SELECT 1 FROM accounts WHERE id = '{payer.AccountId}' FOR NO KEY UPDATE");
            processing = Api.ProcessAsync(id);
            await blocker.WaitForBlockedAsync();

            Assert.Equal(0, await Api.Recovery.RecoverAsync(Ct));
        }

        Assert.Equal(TransactionStatus.Succeeded, (await processing).Status);
        Assert.Equal("40.00 2", await Fixture.ReadAccountAsync(payer));
    }

    [Fact]
    public async Task Payment_that_recovery_failed_first_moves_no_money()
    {
        var payer = await Fixture.AddPayerAsync(50);
        var id = await Fixture.AddPendingAsync(
            TransactionType.Withdrawal, payer.User.Id, payer.AccountId, null, 10, age: TimeSpan.FromMinutes(10));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Api.Faults.Committing = () =>
        {
            Api.Faults.Committing = null;
            locked.SetResult();
            return release.Task.WaitAsync(TimeSpan.FromSeconds(30));
        };

        var recovery = Api.Recovery.RecoverAsync(Ct);
        await locked.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        var processing = Api.ProcessAsync(id);
        await Fixture.WaitForBlockedAsync(1);
        release.SetResult();

        Assert.Equal(1, await recovery);
        Assert.Equal("PROCESSING_TIMEOUT", (await processing).ErrorCode);
        Assert.Equal(
            ["Deposit Succeeded 2", "Withdrawal Failed PROCESSING_TIMEOUT 0"],
            await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal("50.00 1", await Fixture.ReadAccountAsync(payer));
    }

    // Hesap kilitliyken başlatır; en az 8'i gerçekten kilit bekleyince bırakır.
    private async Task<Transaction[]> ProcessTogetherAsync(Payer payer, List<Guid> ids)
    {
        await using var blocker = await Db.OpenAsync();
        await blocker.ExecuteAsync($"SELECT 1 FROM accounts WHERE id = '{payer.AccountId}' FOR NO KEY UPDATE");
        var processing = Task.WhenAll(ids.Select(id => Task.Run(() => Api.ProcessAsync(id))));
        await Fixture.WaitForBlockedAsync(8);
        await blocker.ExecuteAsync("COMMIT");
        return await processing;
    }

    private static async Task AssertMadeOnceAsync(HttpResponseMessage[] responses, HttpResponseMessage repeated)
    {
        Assert.Equal(HttpStatusCode.Created, repeated.StatusCode);
        var first = await repeated.Content.ReadAsStringAsync(Ct);
        var reference = (await repeated.ReadJsonAsync()).GetProperty("reference").GetString();
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Created);
        foreach (var response in responses)
        {
            if (response.StatusCode == HttpStatusCode.Created)
            {
                Assert.Equal(first, await response.Content.ReadAsStringAsync(Ct));
                continue;
            }

            var problem = await response.AssertProblemAsync(HttpStatusCode.Conflict, "TRANSACTION_IN_PROGRESS");
            Assert.Equal(reference, problem.GetProperty("transactionReference").GetString());
            Assert.NotNull(response.Headers.RetryAfter);
        }
    }
}
