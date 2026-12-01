using System.Net;
using System.Text.Json;
using PaySync.Domain.Customers;
using PaySync.Domain.Payments;

namespace PaySync.IntegrationTests;

public sealed class PaymentTests(PaymentFixture fixture) : PaymentTest(fixture), IClassFixture<PaymentFixture>
{
    private const string Pin = PaymentFixture.Pin;
    private const string WrongPin = PaymentFixture.WrongPin;
    private const string ReferencePattern = "^TRX-[0-9]{8}-[0-9A-HJKMNP-TV-Z]{12}$";

    [Theory]
    [InlineData("deposit", "amount", "0")]
    [InlineData("deposit", "amount", "-1")]
    [InlineData("deposit", "amount", "10.001")]
    [InlineData("deposit", "amount", "50000.01")]
    [InlineData("deposit", "currency", "USD")]
    [InlineData("deposit", "description", "a\0b")]
    [InlineData("withdrawal", "amount", "0")]
    [InlineData("withdrawal", "amount", "-1")]
    [InlineData("withdrawal", "amount", "10.001")]
    [InlineData("withdrawal", "amount", "50000.01")]
    [InlineData("withdrawal", "description", "a\0b")]
    [InlineData("transfer", "amount", "0")]
    [InlineData("transfer", "amount", "10.001")]
    [InlineData("transfer", "amount", "50000.01")]
    [InlineData("transfer", "description", "long")]
    [InlineData("transfer", "destinationAccountNumber", "own")]
    public async Task Invalid_payment_is_rejected_and_records_nothing(string type, string field, string value)
    {
        var payer = await Fixture.AddPayerAsync();
        var recipient = await Fixture.AddPayerAsync();
        var body = new Dictionary<string, object>
        {
            ["amount"] = "10",
            ["currency"] = "TRY",
            ["sourceAccountId"] = payer.AccountId,
            ["destinationAccountNumber"] = recipient.AccountNumber,
            [field] = value switch
            {
                "long" => new string('a', PaymentRules.MaxDescriptionLength + 1),
                "own" => payer.AccountNumber,
                _ => value,
            },
        };

        var response = type == "deposit"
            ? await PaymentFixture.SendDepositAsync(Api.Http, payer, body, [PaymentFixture.NewKey()])
            : await Api.Http.SendAsync(HttpMethod.Post, $"/api/v1/{type}s/authorizations", payer.Token, body);

        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(field, Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
        Assert.False(problem.TryGetProperty("transactionReference", out _));
        Assert.Empty(await Fixture.ReadTransactionsAsync(payer));
        Assert.Empty(await Db.QueryAsync(
            $"SELECT id::text FROM payment_authorizations WHERE user_id = '{payer.User.Id}'"));
    }

    [Theory]
    [InlineData("IDEMPOTENCY_KEY_REQUIRED")]
    [InlineData("IDEMPOTENCY_KEY_REQUIRED", "")]
    [InlineData("IDEMPOTENCY_KEY_INVALID", "a b")]
    [InlineData("IDEMPOTENCY_KEY_INVALID", "12345678901234567890123456789012345678901234567890123456789012345")]
    [InlineData("IDEMPOTENCY_KEY_INVALID", "a", "b")]
    public async Task Deposit_needs_one_valid_key(string code, params string[] keys)
    {
        var payer = await Fixture.AddPayerAsync();

        var response = await PaymentFixture.SendDepositAsync(
            Api.Http, payer, new { amount = "10", currency = "TRY" }, keys);

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, code);
        Assert.Empty(await Fixture.ReadTransactionsAsync(payer));
    }

    [Fact]
    public async Task Payments_are_only_for_the_owner()
    {
        var payer = await Fixture.AddPayerAsync();
        var other = await Fixture.AddPayerAsync();
        var authorization = await Fixture.PrepareAsync(payer, "10");
        var admin = other with { Token = await Db.AddTokenAsync(await Db.AddAdminAsync()) };
        var system = Guid.Parse(MigratedDatabase.SystemAccountId);

        foreach (var accountId in new[] { payer.AccountId, system, Guid.NewGuid() })
        {
            await AssertAsync(other with { AccountId = accountId }, HttpStatusCode.NotFound, "NOT_FOUND");
        }

        await AssertAsync(admin, HttpStatusCode.Forbidden, "FORBIDDEN");
        await AssertAsync(other with { Token = "" }, HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        Assert.Equal("0 unused", await Fixture.ReadAuthorizationAsync(authorization));
        Assert.Empty(await Fixture.ReadTransactionsAsync(other));

        async Task AssertAsync(Payer caller, HttpStatusCode status, string code)
        {
            await (await Fixture.DepositAsync(caller, "10")).AssertProblemAsync(status, code);
            foreach (var path in new[] { "withdrawals", "transfers" })
            {
                var response = await Api.Http.SendAsync(
                    HttpMethod.Post, $"/api/v1/{path}/authorizations", caller.Token, new
                    {
                        sourceAccountId = caller.AccountId,
                        destinationAccountNumber = payer.AccountNumber,
                        amount = "10",
                        currency = "TRY",
                    });
                await response.AssertProblemAsync(status, code);
            }

            await (await Fixture.ConfirmAsync(caller, authorization, WrongPin)).AssertProblemAsync(status, code);
        }
    }

    [Theory]
    [InlineData("accounts/{id}/deposits")]
    [InlineData("transfers/authorizations")]
    [InlineData("withdrawals/authorizations")]
    [InlineData("payment-authorizations/{id}/confirm")]
    public async Task Payments_are_limited_by_user(string path)
    {
        await using var api = await PaymentApi.StartAsync(Db.AppConnection, ("RateLimits:PerUserPerMinute", "1"));
        var token = await Db.AddTokenAsync(await Db.AddCustomerAsync(CustomerStatus.Active));
        path = $"/api/v1/{path.Replace("{id}", $"{Guid.NewGuid()}")}";

        await (await api.Http.SendAsync(HttpMethod.Post, path, token, new { }))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await (await api.Http.SendAsync(HttpMethod.Post, path, token, new { }))
            .AssertProblemAsync(HttpStatusCode.TooManyRequests, "RATE_LIMITED");
    }

    [Theory]
    [InlineData("UPDATE customers SET status = 'Suspended' WHERE id = '{payer}'", "CUSTOMER_NOT_ACTIVE")]
    [InlineData("UPDATE accounts SET status = 'Passive' WHERE customer_id = '{payer}'", "ACCOUNT_PASSIVE")]
    [InlineData("UPDATE accounts SET status = 'Closed', closed_at = now() WHERE customer_id = '{payer}'", "ACCOUNT_CLOSED")]
    [InlineData("UPDATE accounts SET status = 'Passive' WHERE customer_id = '{recipient}'", "RECIPIENT_UNAVAILABLE")]
    [InlineData(null, "RECIPIENT_UNAVAILABLE")]
    public async Task Transfer_is_not_prepared_when_it_could_not_work(string? sql, string code)
    {
        var payer = await Fixture.AddPayerAsync();
        var recipient = await Fixture.AddPayerAsync();
        // Sistem hesabının numarası, olmayan numarayla aynı cevabı alır.
        var number = sql is not null
            ? recipient.AccountNumber
            : Assert.Single(await Db.QueryAsync("SELECT account_number FROM accounts WHERE kind = 'System'"));
        if (sql is not null)
        {
            await Db.ExecuteAsync(sql
                .Replace("{payer}", $"{payer.User.CustomerId}").Replace("{recipient}", $"{recipient.User.CustomerId}"));
        }

        var response = await Api.Http.SendAsync(
            HttpMethod.Post, "/api/v1/transfers/authorizations", payer.Token, new
            {
                sourceAccountId = payer.AccountId,
                destinationAccountNumber = number,
                amount = "10",
                currency = "TRY",
            });

        await response.AssertProblemAsync(HttpStatusCode.UnprocessableEntity, code);
    }

    [Fact]
    public async Task Prepared_transfer_is_fixed_and_is_no_transaction_until_it_is_confirmed()
    {
        var payer = await Fixture.AddPayerAsync();
        var recipient = await Fixture.AddPayerAsync();

        // Bakiye henüz 0: hazırlama bakiyeye bakmaz.
        var response = await Api.Http.SendAsync(
            HttpMethod.Post, "/api/v1/transfers/authorizations", payer.Token, new
            {
                sourceAccountId = payer.AccountId,
                destinationAccountNumber = recipient.AccountNumber,
                amount = "40.5",
                currency = "TRY",
                description = "  Café  ",
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var authorization = await response.ReadJsonAsync();
        var hash = PaymentHash.Compute(
            TransactionType.Transfer, payer.User.Id, payer.AccountId, recipient.AccountId, 40.5m, "TRY", "Café");
        Assert.Equal("Transfer", authorization.GetProperty("type").GetString());
        Assert.Equal(payer.AccountNumber, authorization.GetProperty("sourceAccount").GetString());
        Assert.Equal(recipient.AccountNumber, authorization.GetProperty("destinationAccount").GetString());
        Assert.Equal("A*** Y***", authorization.GetProperty("recipientMaskedName").GetString());
        Assert.Equal("40.50", authorization.GetProperty("amount").GetString());
        Assert.Equal("Café", authorization.GetProperty("description").GetString());
        Assert.Equal(Convert.ToHexStringLower(hash), authorization.GetProperty("detailsHash").GetString());
        Assert.InRange(
            authorization.GetProperty("expiresAt").GetDateTimeOffset() - DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(5));
        Assert.Empty(await Fixture.ReadTransactionsAsync(payer));

        // Alıcının sonradan değişen adı ve müşteri durumu hazırlanmış transferi etkilemez.
        await Db.ExecuteAsync(
            $"""
            UPDATE customers SET first_name = 'Eve', status = 'Suspended' WHERE id = '{recipient.User.CustomerId}'
            """);
        Assert.Equal(HttpStatusCode.Created, (await Fixture.DepositAsync(payer, "100")).StatusCode);
        var confirmed = await Fixture.ConfirmAsync(payer, authorization);

        Assert.Equal(HttpStatusCode.Created, confirmed.StatusCode);
        var transaction = await confirmed.ReadJsonAsync();
        var reference = transaction.GetProperty("reference").GetString();
        Assert.Matches(ReferencePattern, reference);
        Assert.Equal($"/api/v1/transactions/{reference}", confirmed.Headers.Location?.ToString());
        Assert.Equal("Succeeded", transaction.GetProperty("status").GetString());
        Assert.Equal("40.50", transaction.GetProperty("amount").GetString());
        Assert.Equal("Café", transaction.GetProperty("description").GetString());
        Assert.Equal(
            $$"""{"accountNumber":"{{payer.AccountNumber}}"}""", transaction.GetProperty("sourceAccount").GetRawText());
        Assert.Equal(
            $$"""{"accountNumber":"********{{recipient.AccountNumber[^4..]}}","maskedName":"A*** Y***"}""",
            transaction.GetProperty("destinationAccount").GetRawText());
        Assert.Equal("59.50 2", await Fixture.ReadAccountAsync(payer));
        Assert.Equal("40.50 1", await Fixture.ReadAccountAsync(recipient));
        // E23: kullanılma ve işlem aynı andan gelir; numaranın günü de öyle.
        Assert.Equal(
            ["true"],
            await Db.QueryAsync(
                $"""
                SELECT (t.created_at = a.consumed_at AND substr(t.reference_number, 5, 8)
                    = to_char(t.created_at AT TIME ZONE 'Europe/Istanbul', 'YYYYMMDD'))::text
                FROM transactions t JOIN payment_authorizations a ON a.id = t.authorization_id
                WHERE t.reference_number = '{reference}'
                """));
    }

    [Fact]
    public async Task Key_of_another_deposit_is_rejected()
    {
        var payer = await Fixture.AddPayerAsync();
        var key = PaymentFixture.NewKey();
        Assert.Equal(HttpStatusCode.Created, (await Fixture.DepositAsync(payer, "10", key)).StatusCode);

        var problem = await (await Fixture.DepositAsync(payer, "10.01", key))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "IDEMPOTENCY_KEY_REUSED");

        Assert.False(problem.TryGetProperty("transactionReference", out _));
        Assert.Equal(["Deposit Succeeded 2"], await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal("10.00 1", await Fixture.ReadAccountAsync(payer));
    }

    [Fact]
    public async Task Completed_payment_gives_its_first_result_again()
    {
        var payer = await Fixture.AddPayerAsync();
        var key = PaymentFixture.NewKey();
        var deposit = await ReadAsync(Fixture.DepositAsync(payer, "10.5", key));
        var authorization = await Fixture.PrepareAsync(payer, "10");
        var withdrawal = await ReadAsync(Fixture.ConfirmAsync(payer, authorization));
        var failing = await Fixture.PrepareAsync(payer, "10");
        var failure = await (await Fixture.ConfirmAsync(payer, failing))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "INSUFFICIENT_FUNDS");
        Assert.Matches(ReferencePattern, failure.GetProperty("transactionReference").GetString());
        await Fixture.DepositAsync(payer, "100");
        var before = await Fixture.ReadTransactionsAsync(payer);

        // Sistem sınırı da sonradan düşmüş olabilir.
        await using var limited = await PaymentApi.StartAsync(
            Db.AppConnection, ("Limits:SystemMaxTransactionLimit", "5"));
        await Db.ExecuteAsync($"UPDATE accounts SET status = 'Passive' WHERE id = '{payer.AccountId}'");

        Assert.Equal(deposit, await ReadAsync(Fixture.DepositAsync(payer, "10.50", key, limited.Http)));
        await (await Fixture.DepositAsync(payer, "10.50", http: limited.Http))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(withdrawal, await ReadAsync(Fixture.ConfirmAsync(payer, authorization, WrongPin)));
        var repeated = await (await Fixture.ConfirmAsync(payer, failing, WrongPin))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "INSUFFICIENT_FUNDS");
        Assert.Equal(
            failure.GetProperty("transactionReference").GetString(),
            repeated.GetProperty("transactionReference").GetString());
        // Kullanılmış yetkilendirme başka ayrıntıyla ilk sonucu vermez.
        await (await Fixture.ConfirmAsync(payer, authorization, detailsHash: new string('0', 64)))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "AUTHORIZATION_MISMATCH");
        Assert.Equal("0 used", await Fixture.ReadAuthorizationAsync(authorization));
        Assert.Equal(before, await Fixture.ReadTransactionsAsync(payer));

        static async Task<string> ReadAsync(Task<HttpResponseMessage> request)
        {
            var response = await request;
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return $"{response.Headers.Location} {await response.Content.ReadAsStringAsync(Ct)}";
        }
    }

    // Kural, hazırlamadan sonra bozulur.
    [Theory]
    [InlineData("UPDATE customers SET status = 'Suspended' WHERE id = '{payer}'", "CUSTOMER_NOT_ACTIVE")]
    [InlineData("UPDATE accounts SET status = 'Passive' WHERE customer_id = '{payer}'", "ACCOUNT_PASSIVE")]
    [InlineData(
        "UPDATE accounts SET status = 'Closed', closed_at = now() WHERE customer_id = '{recipient}'", "ACCOUNT_CLOSED")]
    [InlineData(
        "UPDATE accounts SET balance = 99999999999999900 WHERE customer_id = '{recipient}'", "BALANCE_LIMIT_EXCEEDED")]
    [InlineData("UPDATE customers SET transaction_limit = 99.99 WHERE id = '{payer}'", "TRANSACTION_LIMIT_EXCEEDED")]
    public async Task Broken_rule_is_recorded_as_a_failed_payment(string sql, string code)
    {
        var payer = await Fixture.AddPayerAsync(200);
        var recipient = await Fixture.AddPayerAsync();
        var authorization = await Fixture.PrepareAsync(payer, "100", recipient);
        await Db.ExecuteAsync(sql
            .Replace("{payer}", $"{payer.User.CustomerId}").Replace("{recipient}", $"{recipient.User.CustomerId}"));

        var problem = await (await Fixture.ConfirmAsync(payer, authorization))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, code);

        Assert.Equal(
            [problem.GetProperty("transactionReference").GetString()!],
            await Db.QueryAsync(
                $"""
                SELECT reference_number FROM transactions
                WHERE authorization_id = '{authorization.GetProperty("id")}' AND completed_at IS NOT NULL
                """));
        Assert.Equal(["Deposit Succeeded 2", $"Transfer Failed {code} 0"], await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal("200.00 1", await Fixture.ReadAccountAsync(payer));
        if (code == "BALANCE_LIMIT_EXCEEDED")
        {
            await Db.ExecuteAsync($"UPDATE accounts SET balance = 0 WHERE id = '{recipient.AccountId}'");
        }
    }

    [Fact]
    public async Task Personal_limit_does_not_apply_to_deposits()
    {
        var payer = await Fixture.AddPayerAsync();
        await Db.ExecuteAsync(
            $"UPDATE customers SET transaction_limit = 99.99 WHERE id = '{payer.User.CustomerId}'");

        var withdrawal = await Api.Http.SendAsync(
            HttpMethod.Post, "/api/v1/withdrawals/authorizations", payer.Token,
            new { sourceAccountId = payer.AccountId, amount = "100", currency = "TRY" });

        await withdrawal.AssertProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(HttpStatusCode.Created, (await Fixture.DepositAsync(payer, "100")).StatusCode);
    }

    [Fact]
    public async Task Wrong_pin_is_counted_and_keeps_the_authorization()
    {
        var payer = await Fixture.AddPayerAsync(50);
        var authorization = await Fixture.PrepareAsync(payer, "20");

        var problem = await (await Fixture.ConfirmAsync(payer, authorization, WrongPin))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "PIN_INCORRECT");

        Assert.Equal(4, problem.GetProperty("remainingAttempts").GetInt32());
        Assert.False(problem.TryGetProperty("transactionReference", out _));
        Assert.Equal("1 unused", await Fixture.ReadAuthorizationAsync(authorization));
        Assert.Equal(["Deposit Succeeded 2"], await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal(
            ["PinRejected"], await Db.QueryAsync($"SELECT action FROM audit_logs WHERE entity_id = '{payer.User.Id}'"));

        Assert.Equal(HttpStatusCode.Created, (await Fixture.ConfirmAsync(payer, authorization)).StatusCode);
        Assert.Equal("0 used", await Fixture.ReadAuthorizationAsync(authorization));
        Assert.Equal(
            ["Deposit Succeeded 2", "Withdrawal Succeeded 2"], await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal("30.00 2", await Fixture.ReadAccountAsync(payer));
    }

    [Fact]
    public async Task Fifth_wrong_pin_locks_it_and_a_new_pin_needs_a_new_authorization()
    {
        var payer = await Fixture.AddPayerAsync(50);
        // Ortak yetkilendirme çağrıları PIN'den önce sıraya sokardı; bunları yalnızca PIN kilidi sıralar.
        List<JsonElement> authorizations = [];
        for (var i = 0; i < 7; i++)
        {
            authorizations.Add(await Fixture.PrepareAsync(payer, "20"));
        }

        Api.Faults.HoldUntilAllExecute("FROM pin_credentials", authorizations.Count);

        var responses = await Task.WhenAll(authorizations.Select(a => Fixture.ConfirmAsync(payer, a, WrongPin)));

        var codes = new List<string?>();
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            codes.Add((await response.ReadJsonAsync()).GetProperty("code").GetString());
        }

        Assert.Equal(4, codes.Count(c => c == "PIN_INCORRECT"));
        Assert.Equal(3, codes.Count(c => c == "PIN_LOCKED"));
        Assert.Equal(
            ["5"],
            await Db.QueryAsync(
                $"""
                SELECT count(*) FROM audit_logs WHERE entity_id = '{payer.User.Id}' AND action = 'PinRejected'
                """));
        foreach (var authorization in authorizations)
        {
            Assert.Equal("5 unused", await Fixture.ReadAuthorizationAsync(authorization));
        }

        await AssertRejectedAsync("PIN_LOCKED");

        Assert.Equal(HttpStatusCode.Accepted, (await Api.Http.RequestPinCodeAsync(payer.Token)).StatusCode);
        var code = (await Fixture.Emails.TakeAsync(payer.User.Email!)).Code;
        Assert.Equal(HttpStatusCode.NoContent, (await Api.Http.SetPinAsync(payer.Token, code, Pin)).StatusCode);
        await AssertRejectedAsync("AUTHORIZATION_EXPIRED");

        // Uygulama saati geride olsa da sonra hazırlanan geçerlidir: iki an da veritabanı saatinden gelir.
        Api.Clock.Offset = TimeSpan.FromMinutes(-1);
        Assert.Equal(
            HttpStatusCode.Created,
            (await Fixture.ConfirmAsync(payer, await Fixture.PrepareAsync(payer, "20"))).StatusCode);

        async Task AssertRejectedAsync(string expected) =>
            await (await Fixture.ConfirmAsync(payer, authorizations[0]))
                .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, expected);
    }

    // Hash okunamaz ve anahtar yok; ikisine de bakılmadan önce süresi dolmuş sayılmalı.
    [Fact]
    public async Task Pin_set_at_the_same_moment_expires_the_authorization_before_the_key_is_needed()
    {
        var payer = await Fixture.AddPayerAsync();
        var authorization = await Fixture.PrepareAsync(payer, "10");
        await Db.ExecuteAsync(
            $"""
            UPDATE pin_credentials SET failed_attempts = 2, pin_key_id = 'lost', pin_hash = '!', changed_at =
                (SELECT created_at FROM payment_authorizations WHERE id = '{authorization.GetProperty("id")}')
            WHERE user_id = '{payer.User.Id}'
            """);

        await (await Fixture.ConfirmAsync(payer, authorization, WrongPin))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "AUTHORIZATION_EXPIRED");

        Assert.Equal("2 unused", await Fixture.ReadAuthorizationAsync(authorization));
    }

    [Fact]
    public async Task Pin_with_an_unknown_key_confirms_nothing_and_is_not_counted()
    {
        var payer = await Fixture.AddPayerAsync();
        var authorization = await Fixture.PrepareAsync(payer, "10");
        await Db.ExecuteAsync(
            $"""
            UPDATE pin_credentials SET failed_attempts = 2, pin_key_id = 'lost' WHERE user_id = '{payer.User.Id}'
            """);

        foreach (var pin in new[] { Pin, WrongPin })
        {
            var problem = await (await Fixture.ConfirmAsync(payer, authorization, pin))
                .AssertProblemAsync(HttpStatusCode.ServiceUnavailable, "TEMPORARILY_UNAVAILABLE");
            Assert.False(problem.TryGetProperty("transactionReference", out _));
        }

        Assert.Equal("2 unused", await Fixture.ReadAuthorizationAsync(authorization));
        Assert.Empty(await Fixture.ReadTransactionsAsync(payer));
    }

    [Fact]
    public async Task Authorization_that_expires_while_the_pin_is_checked_is_not_used()
    {
        var payer = await Fixture.AddPayerAsync();
        var authorization = await Fixture.PrepareAsync(payer, "10");
        Task<HttpResponseMessage> request;
        await using (var blocker = await Db.OpenAsync())
        {
            await blocker.ExecuteAsync(
                $"UPDATE pin_credentials SET failed_attempts = 2 WHERE user_id = '{payer.User.Id}'");
            request = Fixture.ConfirmAsync(payer, authorization);
            await blocker.WaitForBlockedAsync();
            Api.Clock.Offset = TimeSpan.FromMinutes(6);
            await blocker.ExecuteAsync("COMMIT");
        }

        // Doğru PIN sayacı sıfırladı.
        await AssertExpiredAsync(request, "0 unused");
        // Artık baştan süresi dolmuş: PIN'e bakılmaz.
        await AssertExpiredAsync(Fixture.ConfirmAsync(payer, authorization, WrongPin), "0 unused");
        Assert.Empty(await Fixture.ReadTransactionsAsync(payer));

        async Task AssertExpiredAsync(Task<HttpResponseMessage> confirmation, string state)
        {
            await (await confirmation).AssertProblemAsync(
                HttpStatusCode.UnprocessableEntity, "AUTHORIZATION_EXPIRED");
            Assert.Equal(state, await Fixture.ReadAuthorizationAsync(authorization));
        }
    }

    [Fact]
    public async Task Authorization_is_confirmed_only_with_its_own_details()
    {
        var payer = await Fixture.AddPayerAsync();
        var authorization = await Fixture.PrepareAsync(payer, "10");
        // Önce hash karşılaştırılır: süresi de dolmuş olsa cevap aynıdır.
        Api.Clock.Offset = TimeSpan.FromMinutes(6);

        await (await Fixture.ConfirmAsync(payer, authorization, WrongPin, new string('0', 64)))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "AUTHORIZATION_MISMATCH");

        Assert.Equal("0 unused", await Fixture.ReadAuthorizationAsync(authorization));
    }

    [Fact]
    public async Task Authorization_changed_in_the_database_is_audited_and_moves_nothing()
    {
        var payer = await Fixture.AddPayerAsync(50);
        var authorization = await Fixture.PrepareAsync(payer, "10");
        var id = authorization.GetProperty("id").GetString();
        await Db.ExecuteAsync(
            $"""
            ALTER TABLE payment_authorizations DISABLE TRIGGER guard_payment_authorization;
            UPDATE payment_authorizations SET amount = 11 WHERE id = '{id}';
            ALTER TABLE payment_authorizations ENABLE TRIGGER guard_payment_authorization
            """);

        var problem = await (await Fixture.ConfirmAsync(payer, authorization, WrongPin))
            .AssertProblemAsync(HttpStatusCode.InternalServerError, "INTEGRITY_CHECK_FAILED");

        Assert.False(problem.TryGetProperty("transactionReference", out _));
        Assert.Equal("0 unused", await Fixture.ReadAuthorizationAsync(authorization));
        Assert.Equal(["Deposit Succeeded 2"], await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal(
            [$"IntegrityCheckFailed PaymentAuthorization {payer.User.Id}"],
            await Db.QueryAsync(
                $"""
                SELECT concat_ws(' ', action, entity_type, actor_user_id) FROM audit_logs WHERE entity_id = '{id}'
                """));
    }

    // TX1 ile TX2 arasında işlem satırı değiştirilir.
    [Fact]
    public async Task Transaction_changed_in_the_database_fails_with_its_number()
    {
        var payer = await Fixture.AddPayerAsync(50);
        var authorization = await Fixture.PrepareAsync(payer, "10");
        Api.Faults.Executing = async command =>
        {
            if (command.StartsWith("SELECT * FROM transactions WHERE id", StringComparison.Ordinal))
            {
                Api.Faults.Executing = null;
                // Ayrı transaction'lar: UPDATE'in ertelenmiş trigger'ı beklerken ALTER TABLE çalışmaz.
                await Db.ExecuteAsync("ALTER TABLE transactions DISABLE TRIGGER guard_transaction");
                await Db.ExecuteAsync(
                    $"""
                    UPDATE transactions SET amount = 11
                    WHERE authorization_id = '{authorization.GetProperty("id")}'
                    """);
                await Db.ExecuteAsync("ALTER TABLE transactions ENABLE TRIGGER guard_transaction");
            }
        };

        var references = new List<string?>();
        for (var i = 0; i < 2; i++)
        {
            var problem = await (await Fixture.ConfirmAsync(payer, authorization))
                .AssertProblemAsync(HttpStatusCode.InternalServerError, "INTEGRITY_CHECK_FAILED");
            references.Add(problem.GetProperty("transactionReference").GetString());
        }

        Assert.Matches(ReferencePattern, references[0]);
        Assert.Equal(references[0], references[1]);
        Assert.Equal("50.00 1", await Fixture.ReadAccountAsync(payer));
    }

    [Theory]
    [InlineData(TransactionType.Deposit, "request hash")]
    [InlineData(TransactionType.Withdrawal, "request hash")]
    [InlineData(TransactionType.Transfer, "request hash")]
    [InlineData(TransactionType.Withdrawal, "details hash")]
    [InlineData(TransactionType.Transfer, "not consumed")]
    [InlineData(TransactionType.Withdrawal, "authorization user")]
    [InlineData(TransactionType.Deposit, "account owner")]
    [InlineData(TransactionType.Withdrawal, "account owner")]
    [InlineData(TransactionType.Transfer, "system account")]
    public async Task Transaction_that_does_not_fit_fails_and_is_audited(TransactionType type, string spoiled)
    {
        var payer = await Fixture.AddPayerAsync(50);
        var other = await Fixture.AddPayerAsync(50);
        var own = spoiled == "account owner" ? other.AccountId : payer.AccountId;
        Guid? recipient = type != TransactionType.Transfer ? null
            : spoiled == "system account" ? Guid.Parse(MigratedDatabase.SystemAccountId)
            : other.AccountId;
        var id = await Fixture.AddPendingAsync(
            type,
            payer.User.Id,
            type == TransactionType.Deposit ? null : own,
            type == TransactionType.Deposit ? own : recipient,
            10,
            spoiled,
            spoiled == "authorization user" ? other.User.Id : null);

        var transaction = await Api.ProcessAsync(id);

        Assert.Equal(
            (TransactionStatus.Failed, "INTEGRITY_CHECK_FAILED"), (transaction.Status, transaction.ErrorCode));
        Assert.Equal(
            ["Deposit Succeeded 2", $"{type} Failed INTEGRITY_CHECK_FAILED 0"],
            await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal(
            ["IntegrityCheckFailed Transaction"],
            await Db.QueryAsync(
                $"SELECT concat_ws(' ', action, entity_type) FROM audit_logs WHERE entity_id = '{id}'"));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    public async Task Taken_number_is_replaced_up_to_twice(bool isDeposit, int collisions)
    {
        var payer = await Fixture.AddPayerAsync(50);
        var taken = Assert.Single(await Db.QueryAsync(
            $"SELECT reference_number FROM transactions WHERE initiated_by_user_id = '{payer.User.Id}'"));
        var authorization = await Fixture.PrepareAsync(payer, "10");
        var key = PaymentFixture.NewKey();
        // Adı, guard_transaction'dan sonra çalışmasını sağlar.
        await Fixture.AddTriggerAsync(
            "TRIGGER test_fault BEFORE INSERT ON transactions",
            $"IF n <= {collisions} THEN NEW.reference_number := '{taken}'; END IF");

        if (collisions == 3)
        {
            var problem = await (await SendAsync())
                .AssertProblemAsync(HttpStatusCode.ServiceUnavailable, "TEMPORARILY_UNAVAILABLE");
            Assert.False(problem.TryGetProperty("transactionReference", out _));
            Assert.Equal(["Deposit Succeeded 2"], await Fixture.ReadTransactionsAsync(payer));
            Assert.Equal("0 unused", await Fixture.ReadAuthorizationAsync(authorization));
        }

        Assert.Equal(HttpStatusCode.Created, (await SendAsync()).StatusCode);
        Assert.Equal(
            ["Deposit Succeeded 2", isDeposit ? "Deposit Succeeded 2" : "Withdrawal Succeeded 2"],
            await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal([$"{collisions + 1}"], await Db.QueryAsync("SELECT last_value FROM test_fault_calls"));

        Task<HttpResponseMessage> SendAsync() =>
            isDeposit ? Fixture.DepositAsync(payer, "10", key) : Fixture.ConfirmAsync(payer, authorization);
    }

    [Fact]
    public async Task Posting_time_never_goes_back_within_an_account()
    {
        var payer = await Fixture.AddPayerAsync(50);
        var recipient = await Fixture.AddPayerAsync();
        Api.Clock.Offset = TimeSpan.FromMinutes(1);
        await Fixture.DepositAsync(recipient, "1");
        Api.Clock.Offset = TimeSpan.Zero;

        // Geri kalan saatle: transfer iki hesabın en büyüğünü, çekme kaynağın son değerini alır.
        Assert.Equal(
            HttpStatusCode.Created,
            (await Fixture.ConfirmAsync(payer, await Fixture.PrepareAsync(payer, "10", recipient))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Created,
            (await Fixture.ConfirmAsync(payer, await Fixture.PrepareAsync(payer, "10"))).StatusCode);

        var later = Assert.Single(await Db.QueryAsync(
            $"""
            SELECT posted_at::text FROM ledger_entries
            WHERE account_id = '{recipient.AccountId}' AND account_version = 1
            """));
        Assert.Equal(
            [$"Transfer 2 {later} {later}", $"Withdrawal 2 {later} {later}"],
            await Db.QueryAsync(
                $"""
                SELECT concat_ws(' ', t.type, count(*), min(e.posted_at), max(e.posted_at))
                FROM ledger_entries e JOIN transactions t ON t.id = e.transaction_id
                WHERE t.initiated_by_user_id = '{payer.User.Id}' AND t.type <> 'Deposit'
                GROUP BY t.id ORDER BY t.id
                """));
    }

    [Fact]
    public async Task Version_without_its_entry_rolls_the_payment_back()
    {
        var payer = await Fixture.AddPayerAsync();
        await Db.ExecuteAsync($"UPDATE accounts SET version = 1 WHERE id = '{payer.AccountId}'");

        var problem = await (await Fixture.DepositAsync(payer, "10"))
            .AssertProblemAsync(HttpStatusCode.InternalServerError, "INTERNAL_ERROR");

        Assert.Matches(ReferencePattern, problem.GetProperty("transactionReference").GetString());
        Assert.Equal(["Deposit Pending 0"], await Fixture.ReadTransactionsAsync(payer));
        Assert.Equal("0.00 1", await Fixture.ReadAccountAsync(payer));
        await Db.ExecuteAsync($"UPDATE accounts SET version = 0 WHERE id = '{payer.AccountId}'");
    }
}
