using System.Globalization;
using Npgsql;

namespace PaySync.IntegrationTests;

// Denge trigger'ı commit'te çalışır, bu yüzden testler app rolüyle commit eder; her biri kendi hesaplarını ve transaction'ını yaratır.
// Kayıt "yön hesap tutar" biçimindedir; sondaki "wrong-version" sürüm kuralını tersine çevirir (sistem hesabında dolu, müşteri hesabında NULL).
public class LedgerPostingTests(MigratedDatabase db) : IClassFixture<MigratedDatabase>
{
    private static long s_accountNumber = 200_000_000_000;

    private readonly Guid _transactionId = Guid.NewGuid();

    private readonly Dictionary<string, string> _accounts = new()
    {
        ["source"] = Guid.NewGuid().ToString(),
        ["destination"] = Guid.NewGuid().ToString(),
        ["other"] = Guid.NewGuid().ToString(),
        ["system"] = MigratedDatabase.SystemAccountId,
    };

    [Theory]
    [InlineData("Deposit", "Succeeded", "Debit system 100.00", "Credit destination 100.00")]
    [InlineData("Withdrawal", "Succeeded", "Debit source 100.00", "Credit system 100.00")]
    [InlineData("Transfer", "Succeeded", "Debit source 100.00", "Credit destination 100.00")]
    [InlineData("Transfer", "Failed")]
    public async Task Valid_posting_is_committed(string type, string status, params string[] entries)
    {
        await CommitPendingAsync(type);

        await using (var session = await PostAsync(status, entries))
        {
            await session.CommitAsync();
        }

        Assert.Equal($"{status} {entries.Length}", await StateAsync());
    }

    [Theory]
    [InlineData("Deposit", "Succeeded")]
    [InlineData("Withdrawal", "Succeeded")]
    [InlineData("Transfer", "Succeeded")]
    [InlineData("Transfer", "Succeeded", "Debit source 100.00")]
    [InlineData("Transfer", "Succeeded", "Credit destination 100.00")]
    [InlineData("Transfer", "Pending", "Debit source 100.00", "Credit destination 100.00")]
    [InlineData("Transfer", "Failed", "Debit source 100.00", "Credit destination 100.00")]
    [InlineData("Transfer", "Succeeded", "Debit source 99.99", "Credit destination 100.00")]
    [InlineData("Transfer", "Succeeded", "Debit source 100.00", "Credit destination 100.01")]
    [InlineData("Transfer", "Succeeded", "Debit source 99.99", "Credit destination 99.99")]
    [InlineData("Deposit", "Succeeded", "Debit system 100.00", "Credit other 100.00")]
    [InlineData("Withdrawal", "Succeeded", "Debit other 100.00", "Credit system 100.00")]
    [InlineData("Transfer", "Succeeded", "Debit other 100.00", "Credit destination 100.00")]
    [InlineData("Transfer", "Succeeded", "Debit source 100.00", "Credit other 100.00")]
    [InlineData("Transfer", "Succeeded", "Debit source 100.00", "Credit source 100.00")]
    [InlineData("Transfer", "Succeeded", "Debit destination 100.00", "Credit destination 100.00")]
    [InlineData("Deposit", "Succeeded", "Debit system 100.00", "Credit system 100.00")]
    [InlineData("Transfer", "Succeeded", "Debit system 100.00", "Credit destination 100.00")]
    [InlineData("Transfer", "Succeeded", "Debit source 100.00", "Credit system 100.00")]
    // Sistem hesabının yerinde müşteri hesabı; sürümsüz olanı yalnızca hesap türü ele verir.
    [InlineData("Deposit", "Succeeded", "Debit other 100.00", "Credit destination 100.00")]
    [InlineData("Deposit", "Succeeded", "Debit other 100.00 wrong-version", "Credit destination 100.00")]
    [InlineData("Withdrawal", "Succeeded", "Debit source 100.00", "Credit other 100.00")]
    [InlineData("Withdrawal", "Succeeded", "Debit source 100.00", "Credit other 100.00 wrong-version")]
    [InlineData("Deposit", "Succeeded", "Debit destination 100.00", "Credit system 100.00")]
    [InlineData("Withdrawal", "Succeeded", "Debit system 100.00", "Credit source 100.00")]
    [InlineData("Transfer", "Succeeded", "Debit destination 100.00", "Credit source 100.00")]
    [InlineData("Transfer", "Succeeded", "Debit source 100.00 wrong-version", "Credit destination 100.00")]
    [InlineData("Transfer", "Succeeded", "Debit source 100.00", "Credit destination 100.00 wrong-version")]
    [InlineData("Deposit", "Succeeded", "Debit system 100.00 wrong-version", "Credit destination 100.00")]
    [InlineData("Withdrawal", "Succeeded", "Debit source 100.00", "Credit system 100.00 wrong-version")]
    public async Task Invalid_posting_fails_at_commit(string type, string status, params string[] entries)
    {
        await CommitPendingAsync(type);

        await AssertCommitFailsAsync(status, entries);

        Assert.Equal("Pending 0", await StateAsync());
    }

    // İşlemin sistem hesabını göstermesini başka kural engellemez; kayıt, doğru sistem ya da müşteri kaydı gibi görünür.
    [Theory]
    [InlineData("Credit system 100.00")]
    [InlineData("Credit system 100.00 wrong-version")]
    public async Task Transfer_to_the_system_account_fails_at_commit(string credit)
    {
        _accounts["destination"] = MigratedDatabase.SystemAccountId;
        await CommitPendingAsync("Transfer");

        await AssertCommitFailsAsync("Succeeded", "Debit source 100.00", credit);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Failed")]
    public async Task Entry_added_to_a_committed_transaction_fails_at_commit(string status)
    {
        await CommitPendingAsync("Transfer");
        if (status != "Pending")
        {
            await using var session = await PostAsync(status);
            await session.CommitAsync();
        }

        await AssertCommitFailsAsync("Pending", "Debit source 100.00");

        Assert.Equal($"{status} 0", await StateAsync());
    }

    [Theory]
    [InlineData("Debit other 100.00")]
    [InlineData("Credit other 100.00")]
    public async Task Entry_added_to_a_succeeded_transaction_is_a_duplicate(string entry)
    {
        await CommitTransferAsync();
        await using var session = await db.AsAppAsync();

        var error = await session.FailsAsync(EntrySql(entry, 1));

        Assert.Equal(
            (PostgresErrorCodes.UniqueViolation, "uq_ledger_entries_transaction_id_direction"),
            (error.SqlState, error.ConstraintName));
    }

    // DatabaseRoleTests app rolünün buna yetkisi olmadığını gösterir. CASCADE foreign key'lerin TRUNCATE'i
    // önce reddetmesini engeller. Mesaj trigger'ın tablosunu söyler.
    [Theory]
    [InlineData("UPDATE ledger_entries SET amount = 1", "reject_mutation", "ledger_entries")]
    [InlineData("DELETE FROM ledger_entries", "reject_mutation", "ledger_entries")]
    [InlineData("TRUNCATE ledger_entries", "reject_mutation", "ledger_entries")]
    [InlineData("UPDATE transactions SET amount = 1", "guard_transaction", "a transaction")]
    [InlineData("DELETE FROM transactions", "reject_removal", "rows of transactions")]
    [InlineData("TRUNCATE transactions CASCADE", "reject_removal", "rows of transactions")]
    [InlineData("UPDATE payment_authorizations SET amount = 1", "guard_payment_authorization", "an authorization")]
    [InlineData("DELETE FROM payment_authorizations", "reject_removal", "rows of payment_authorizations")]
    [InlineData("TRUNCATE payment_authorizations CASCADE", "reject_removal", "rows of payment_authorizations")]
    public async Task Committed_rows_cannot_be_changed_even_by_the_owner(string sql, string constraint, string message)
    {
        await CommitTransferAsync();
        await using var session = await db.AsMigratorAsync();

        var error = await session.FailsAsync(sql);

        Assert.Equal((PostgresErrorCodes.CheckViolation, constraint), (error.SqlState, error.ConstraintName));
        Assert.StartsWith(message, error.MessageText);
    }

    private async Task CommitTransferAsync()
    {
        await CommitPendingAsync("Transfer");
        await using var session = await PostAsync("Succeeded", "Debit source 100.00", "Credit destination 100.00");
        await session.CommitAsync();
    }

    private async Task CommitPendingAsync(string type)
    {
        await using var session = await db.AsAppAsync();
        foreach (var id in _accounts.Values.Except([MigratedDatabase.SystemAccountId]))
        {
            var number = Interlocked.Increment(ref s_accountNumber).ToString(CultureInfo.InvariantCulture);
            await session.ExecuteAsync(Rows.Account(("id", $"'{id}'"), ("account_number", $"'{number}'")));
        }

        var source = type == "Deposit" ? "NULL" : $"'{_accounts["source"]}'";
        var destination = type == "Withdrawal" ? "NULL" : $"'{_accounts["destination"]}'";
        var authorization = "NULL";
        if (type != "Deposit")
        {
            authorization = $"'{Guid.NewGuid()}'";
            await session.ExecuteAsync(Rows.PaymentAuthorization(
                ("id", authorization), ("type", $"'{type}'"), ("source_account_id", source),
                ("destination_account_id", destination),
                ("recipient_masked_name", type == "Transfer" ? "'A*** B***'" : "NULL")));
            Assert.Equal(1, await session.ExecuteAsync(
                $"UPDATE payment_authorizations SET consumed_at = now() WHERE id = {authorization}"));
        }

        await session.ExecuteAsync(Rows.Transaction(
            ("id", $"'{_transactionId}'"), ("type", $"'{type}'"), ("authorization_id", authorization),
            ("idempotency_key", type == "Deposit" ? "gen_random_uuid()::text" : "NULL"),
            ("source_account_id", source), ("destination_account_id", destination)));
        await session.CommitAsync();
    }

    private async Task<RolledBackSession> PostAsync(string status, params string[] entries)
    {
        var session = await db.AsAppAsync();
        try
        {
            for (var i = 0; i < entries.Length; i++)
            {
                Assert.Equal(1, await session.ExecuteAsync(EntrySql(entries[i], i + 1)));
            }

            if (status != "Pending")
            {
                Assert.Equal(1, await session.ExecuteAsync(
                    $"""
                    UPDATE transactions SET status = '{status}', completed_at = now(),
                        error_code = {(status == "Failed" ? "'E'" : "NULL")}
                    WHERE id = '{_transactionId}'
                    """));
            }

            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    private async Task AssertCommitFailsAsync(string status, params string[] entries)
    {
        await using var session = await PostAsync(status, entries);

        var error = await Assert.ThrowsAsync<PostgresException>(session.CommitAsync);

        Assert.Equal(
            (PostgresErrorCodes.CheckViolation, "check_transaction_posting"), (error.SqlState, error.ConstraintName));
    }

    private string EntrySql(string entry, int version)
    {
        var parts = entry.Split(' ');
        var hasVersion = parts[1] != "system" ^ parts is [.., "wrong-version"];
        return Rows.LedgerEntry(
            ("transaction_id", $"'{_transactionId}'"), ("direction", $"'{parts[0]}'"),
            ("account_id", $"'{_accounts[parts[1]]}'"), ("amount", parts[2]),
            ("balance_after", hasVersion ? "100.00" : "NULL"),
            ("account_version", hasVersion ? version.ToString(CultureInfo.InvariantCulture) : "NULL"));
    }

    private async Task<string> StateAsync()
    {
        await using var session = await db.AsAppAsync();
        return Assert.Single(await session.QueryAsync(
            $"""
            SELECT status || ' ' || (SELECT count(*) FROM ledger_entries WHERE transaction_id = t.id)
            FROM transactions t WHERE id = '{_transactionId}'
            """));
    }
}
