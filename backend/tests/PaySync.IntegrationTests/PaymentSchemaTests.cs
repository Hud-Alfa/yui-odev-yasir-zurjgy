using Npgsql;

namespace PaySync.IntegrationTests;

// Raw SQL as the table owner, like SchemaConstraintTests. Nothing is committed, so the
// deferred trigger does not run here; LedgerPostingTests covers it.
public class PaymentSchemaTests(MigratedDatabase db) : IClassFixture<MigratedDatabase>
{
    private const string Now = "now()";
    private const string Account = $"'{MigratedDatabase.AccountId}'";
    private const string OtherAccount = $"'{MigratedDatabase.SystemAccountId}'";
    private const string NewId = "gen_random_uuid()";
    private const string TransactionId = "'019acf00-0000-7000-8000-0000000000e1'";

    public static TheoryData<string, string[]> Columns => new()
    {
        {
            "payment_authorizations",
            [
                "id uuid NOT NULL", "user_id uuid NOT NULL", "type character varying(10) NOT NULL",
                "source_account_id uuid NOT NULL", "destination_account_id uuid",
                "recipient_masked_name character varying(210)", "amount numeric(19,2) NOT NULL",
                "currency character(3) NOT NULL", "description character varying(140)",
                "details_hash bytea NOT NULL", "hash_version smallint NOT NULL",
                "created_at timestamp with time zone NOT NULL", "expires_at timestamp with time zone NOT NULL",
                "consumed_at timestamp with time zone",
            ]
        },
        {
            "transactions",
            [
                "id uuid NOT NULL", "reference_number character varying(25) NOT NULL",
                "type character varying(10) NOT NULL", "status character varying(10) NOT NULL",
                "initiated_by_user_id uuid NOT NULL", "authorization_id uuid",
                "idempotency_key character varying(64)", "request_hash bytea NOT NULL",
                "hash_version smallint NOT NULL", "source_account_id uuid", "destination_account_id uuid",
                "amount numeric(19,2) NOT NULL", "currency character(3) NOT NULL",
                "description character varying(140)", "error_code character varying(50)",
                "created_at timestamp with time zone NOT NULL", "completed_at timestamp with time zone",
            ]
        },
        {
            "ledger_entries",
            [
                "id uuid NOT NULL", "transaction_id uuid NOT NULL", "account_id uuid NOT NULL",
                "direction character varying(6) NOT NULL", "amount numeric(19,2) NOT NULL",
                "balance_after numeric(19,2)", "account_version bigint",
                "posted_at timestamp with time zone NOT NULL",
            ]
        },
    };

    [Theory]
    [MemberData(nameof(Columns))]
    public async Task Columns_are_exactly_the_planned_ones(string table, string[] expected)
    {
        await using var session = await db.AsMigratorAsync();

        Assert.Equal(expected, await session.QueryAsync(
            $"""
            SELECT attname || ' ' || format_type(atttypid, atttypmod) || CASE WHEN attnotnull THEN ' NOT NULL' ELSE '' END
            FROM pg_attribute
            WHERE attrelid = '{table}'::regclass AND attnum > 0 AND NOT attisdropped AND NOT atthasdef
            ORDER BY attnum
            """));
    }

    // Guards the tests below: a new constraint must come with its own test.
    [Fact]
    public async Task Constraints_and_the_partial_index_are_exactly_the_planned_ones()
    {
        await using var session = await db.AsMigratorAsync();

        Assert.Equal(
            [
                "ck_ledger_entries_account_version", "ck_ledger_entries_amount", "ck_ledger_entries_balance_after",
                "ck_ledger_entries_customer_fields", "ck_ledger_entries_direction",
                "ck_payment_authorizations_amount", "ck_payment_authorizations_consumed_at",
                "ck_payment_authorizations_currency", "ck_payment_authorizations_details_hash",
                "ck_payment_authorizations_expires_at", "ck_payment_authorizations_hash_version",
                "ck_payment_authorizations_type", "ck_payment_authorizations_type_fields",
                "ck_transactions_amount", "ck_transactions_currency", "ck_transactions_hash_version",
                "ck_transactions_reference_number", "ck_transactions_request_hash", "ck_transactions_status",
                "ck_transactions_status_fields", "ck_transactions_type", "ck_transactions_type_accounts",
                "ck_transactions_type_request",
            ],
            await ConstraintsAsync("conname::text", "c"));
        Assert.Equal(
            [
                "fk_ledger_entries_accounts_account_id account_id accounts",
                "fk_ledger_entries_transactions_transaction_id transaction_id transactions",
                "fk_payment_authorizations_accounts_destination_account_id destination_account_id accounts",
                "fk_payment_authorizations_accounts_source_account_id source_account_id accounts",
                "fk_payment_authorizations_users_user_id user_id users",
                "fk_transactions_accounts_destination_account_id destination_account_id accounts",
                "fk_transactions_accounts_source_account_id source_account_id accounts",
                "fk_transactions_payment_authorizations_authorization_id authorization_id payment_authorizations",
                "fk_transactions_users_initiated_by_user_id initiated_by_user_id users",
            ],
            await ConstraintsAsync(
                """
                conname || ' ' || (SELECT attname FROM pg_attribute WHERE attrelid = conrelid AND attnum = conkey[1])
                    || ' ' || confrelid::regclass
                """,
                "f"));
        Assert.Equal(
            [
                "CREATE INDEX ix_transactions_pending_created_at_id ON public.transactions "
                + "USING btree (created_at, id) WHERE ((status)::text = 'Pending'::text)",
            ],
            await session.QueryAsync(
                "SELECT indexdef FROM pg_indexes WHERE indexname = 'ix_transactions_pending_created_at_id'"));

        Task<List<string>> ConstraintsAsync(string columns, string type) => session.QueryAsync(
            $"""
            SELECT {columns} FROM pg_constraint
            WHERE contype = '{type}' AND conrelid IN
                ('payment_authorizations'::regclass, 'transactions'::regclass, 'ledger_entries'::regclass)
            ORDER BY conname::text COLLATE "C"
            """);
    }

    [Theory]
    [InlineData("amount", "0", "ck_payment_authorizations_amount")]
    [InlineData("amount", "-0.01", "ck_payment_authorizations_amount")]
    [InlineData("amount", "'NaN'", "ck_payment_authorizations_amount")]
    [InlineData("currency", "'USD'", "ck_payment_authorizations_currency")]
    [InlineData("details_hash", "decode(repeat('00', 31), 'hex')", "ck_payment_authorizations_details_hash")]
    [InlineData("hash_version", "2", "ck_payment_authorizations_hash_version")]
    [InlineData("expires_at", Now, "ck_payment_authorizations_expires_at")]
    [InlineData("consumed_at", "now() + interval '5 minutes'", "ck_payment_authorizations_consumed_at")]
    [InlineData("type", "'Deposit'", "ck_payment_authorizations_type")]
    public async Task Authorization_check_rejects(string column, string sql, string constraint)
    {
        await AssertRejectedAsync(Rows.PaymentAuthorization((column, sql)), constraint);
    }

    [Theory]
    [InlineData("'Withdrawal'", OtherAccount, "NULL")]
    [InlineData("'Withdrawal'", "NULL", "'A*** B***'")]
    [InlineData("'Transfer'", "NULL", "'A*** B***'")]
    [InlineData("'Transfer'", OtherAccount, "NULL")]
    [InlineData("'Transfer'", "NULL", "NULL")]
    [InlineData("'Transfer'", Account, "'A*** B***'")]
    public async Task Authorization_type_fields_reject(string type, string destination, string recipient)
    {
        await AssertRejectedAsync(
            Rows.PaymentAuthorization(
                ("type", type), ("destination_account_id", destination), ("recipient_masked_name", recipient)),
            "ck_payment_authorizations_type_fields");
    }

    [Theory]
    [InlineData("amount", "0", "ck_transactions_amount")]
    [InlineData("amount", "-0.01", "ck_transactions_amount")]
    [InlineData("amount", "'NaN'", "ck_transactions_amount")]
    [InlineData("currency", "'USD'", "ck_transactions_currency")]
    [InlineData("request_hash", "decode(repeat('00', 33), 'hex')", "ck_transactions_request_hash")]
    [InlineData("hash_version", "2", "ck_transactions_hash_version")]
    [InlineData("type", "'Other'", "ck_transactions_type")]
    [InlineData("reference_number", "'TRX-20261201-00000000000'", "ck_transactions_reference_number")]
    [InlineData("reference_number", "'TRX-20261201-00000000000I'", "ck_transactions_reference_number")]
    [InlineData("reference_number", "'TRX-20261201-00000000000a'", "ck_transactions_reference_number")]
    [InlineData("reference_number", "'TRX-2026120١-000000000000'", "ck_transactions_reference_number")]
    public async Task Transaction_check_rejects(string column, string sql, string constraint)
    {
        await AssertRejectedAsync(Rows.Transaction((column, sql)), constraint);
    }

    [Theory]
    [InlineData("'Deposit'", Account, OtherAccount)]
    [InlineData("'Deposit'", Account, "NULL")]
    [InlineData("'Deposit'", "NULL", "NULL")]
    [InlineData("'Withdrawal'", Account, OtherAccount)]
    [InlineData("'Withdrawal'", "NULL", Account)]
    [InlineData("'Withdrawal'", "NULL", "NULL")]
    [InlineData("'Transfer'", Account, "NULL")]
    [InlineData("'Transfer'", "NULL", Account)]
    [InlineData("'Transfer'", "NULL", "NULL")]
    [InlineData("'Transfer'", Account, Account)]
    public async Task Transaction_accounts_reject(string type, string source, string destination)
    {
        var deposit = type == "'Deposit'";

        await AssertRejectedAsync(
            Rows.Transaction(
                ("type", type), ("source_account_id", source), ("destination_account_id", destination),
                ("authorization_id", deposit ? "NULL" : NewId), ("idempotency_key", deposit ? "'key'" : "NULL")),
            "ck_transactions_type_accounts");
    }

    [Theory]
    [InlineData("'Deposit'", "NULL", "NULL")]
    [InlineData("'Deposit'", NewId, "NULL")]
    [InlineData("'Deposit'", NewId, "'key'")]
    [InlineData("'Deposit'", "NULL", "''")]
    [InlineData("'Deposit'", "NULL", "'a b'")]
    [InlineData("'Deposit'", "NULL", "'é'")]
    [InlineData("'Withdrawal'", "NULL", "NULL")]
    [InlineData("'Withdrawal'", "NULL", "'key'")]
    [InlineData("'Withdrawal'", NewId, "'key'")]
    [InlineData("'Transfer'", "NULL", "NULL")]
    [InlineData("'Transfer'", "NULL", "'key'")]
    [InlineData("'Transfer'", NewId, "'key'")]
    public async Task Transaction_request_source_rejects(string type, string authorization, string key)
    {
        await AssertRejectedAsync(
            Rows.Transaction(
                ("type", type), ("authorization_id", authorization), ("idempotency_key", key),
                ("source_account_id", type == "'Deposit'" ? "NULL" : OtherAccount),
                ("destination_account_id", type == "'Withdrawal'" ? "NULL" : Account)),
            "ck_transactions_type_request");
    }

    [Theory]
    [InlineData("Pending", Now, "NULL")]
    [InlineData("Pending", "NULL", "'E'")]
    [InlineData("Pending", Now, "'E'")]
    [InlineData("Succeeded", "NULL", "NULL")]
    [InlineData("Succeeded", "NULL", "'E'")]
    [InlineData("Succeeded", Now, "'E'")]
    [InlineData("Failed", "NULL", "NULL")]
    [InlineData("Failed", "NULL", "'E'")]
    [InlineData("Failed", Now, "NULL")]
    public async Task Transaction_status_fields_reject(string status, string completedAt, string errorCode)
    {
        await using var session = await db.AsMigratorAsync();
        string sql;
        if (status == "Pending")
        {
            sql = Rows.Transaction(("completed_at", completedAt), ("error_code", errorCode));
        }
        else
        {
            await session.ExecuteAsync(Rows.Transaction());
            sql = $"UPDATE transactions SET status = '{status}', completed_at = {completedAt}, error_code = {errorCode}";
        }

        AssertError(await session.FailsAsync(sql), "ck_transactions_status_fields");
    }

    // Only pending rows can be inserted, so the trigger has to step aside. The rollback
    // enables it again.
    [Fact]
    public async Task Transaction_status_rejects_unknown_values()
    {
        await using var session = await db.AsMigratorAsync();
        await session.ExecuteAsync("ALTER TABLE transactions DISABLE TRIGGER guard_transaction");

        AssertError(await session.FailsAsync(Rows.Transaction(("status", "'Other'"))), "ck_transactions_status");
    }

    [Theory]
    [InlineData("amount", "0", "ck_ledger_entries_amount")]
    [InlineData("amount", "-0.01", "ck_ledger_entries_amount")]
    [InlineData("amount", "'NaN'", "ck_ledger_entries_amount")]
    [InlineData("balance_after", "-0.01", "ck_ledger_entries_balance_after")]
    [InlineData("balance_after", "'NaN'", "ck_ledger_entries_balance_after")]
    [InlineData("balance_after", "NULL", "ck_ledger_entries_customer_fields")]
    [InlineData("account_version", "NULL", "ck_ledger_entries_customer_fields")]
    [InlineData("account_version", "0", "ck_ledger_entries_account_version")]
    [InlineData("direction", "'Other'", "ck_ledger_entries_direction")]
    public async Task Ledger_entry_check_rejects(string column, string sql, string constraint)
    {
        await AssertRejectedAsync(Rows.LedgerEntry((column, sql)), constraint);
    }

    [Fact]
    public async Task Transaction_keys_are_unique_but_null_keys_are_not()
    {
        await using var session = await db.AsMigratorAsync();
        const string authorization = "'019acf00-0000-7000-8000-0000000000d1'";
        const string otherAuthorization = "'019acf00-0000-7000-8000-0000000000d2'";
        await session.ExecuteAsync(Rows.PaymentAuthorization(("id", authorization)));
        await session.ExecuteAsync(Rows.PaymentAuthorization(("id", otherAuthorization)));
        await session.ExecuteAsync(Withdrawal(authorization));
        await session.ExecuteAsync(
            Rows.Transaction(("reference_number", "'TRX-20261201-ABCDEFGHJKMN'"), ("idempotency_key", "'key'")));

        // Neither withdrawal has an idempotency key, and neither deposit has an authorization.
        Assert.Equal(1, await session.ExecuteAsync(Withdrawal(otherAuthorization)));
        Assert.Equal(1, await session.ExecuteAsync(Rows.Transaction()));
        // Another user can use the same key.
        const string admin = "'019acf00-0000-7000-8000-0000000000f2'";
        await session.ExecuteAsync(Rows.NewAdmin(("id", admin)));
        Assert.Equal(1, await session.ExecuteAsync(
            Rows.Transaction(("initiated_by_user_id", admin), ("idempotency_key", "'key'"))));

        AssertError(
            await session.FailsAsync(Withdrawal(authorization)),
            "uq_transactions_authorization_id", PostgresErrorCodes.UniqueViolation);
        AssertError(
            await session.FailsAsync(Rows.Transaction(("idempotency_key", "'key'"))),
            "uq_transactions_initiated_by_user_id_idempotency_key", PostgresErrorCodes.UniqueViolation);
        AssertError(
            await session.FailsAsync(Rows.Transaction(("reference_number", "'TRX-20261201-ABCDEFGHJKMN'"))),
            "uq_transactions_reference_number", PostgresErrorCodes.UniqueViolation);

        static string Withdrawal(string id) => Rows.Transaction(
            ("type", "'Withdrawal'"), ("authorization_id", id), ("idempotency_key", "NULL"),
            ("source_account_id", Account), ("destination_account_id", "NULL"));
    }

    [Fact]
    public async Task Ledger_directions_and_account_versions_are_unique()
    {
        await using var session = await db.AsMigratorAsync();
        const string otherTransaction = "'019acf00-0000-7000-8000-0000000000e2'";
        await session.ExecuteAsync(Rows.Transaction(("id", TransactionId)));
        await session.ExecuteAsync(Rows.Transaction(("id", otherTransaction)));
        await session.ExecuteAsync(Rows.LedgerEntry(("transaction_id", TransactionId)));

        AssertError(
            await session.FailsAsync(Rows.LedgerEntry(("transaction_id", TransactionId), ("account_version", "2"))),
            "uq_ledger_entries_transaction_id_direction", PostgresErrorCodes.UniqueViolation);
        AssertError(
            await session.FailsAsync(Rows.LedgerEntry(("transaction_id", otherTransaction))),
            "uq_ledger_entries_account_id_account_version", PostgresErrorCodes.UniqueViolation);
    }

    [Theory]
    [InlineData("'Succeeded'", Now, "NULL")]
    [InlineData("'Failed'", Now, "'E'")]
    [InlineData("NULL", "NULL", "NULL")]
    public async Task Transaction_can_only_be_inserted_as_pending(string status, string completedAt, string errorCode)
    {
        await AssertRejectedAsync(
            Rows.Transaction(("status", status), ("completed_at", completedAt), ("error_code", errorCode)),
            "guard_transaction");
    }

    [Theory]
    [InlineData("Pending", "Succeeded", true)]
    [InlineData("Pending", "Failed", true)]
    [InlineData("Pending", "Pending", false)]
    [InlineData("Succeeded", "Pending", false)]
    [InlineData("Succeeded", "Succeeded", false)]
    [InlineData("Succeeded", "Failed", false)]
    [InlineData("Failed", "Pending", false)]
    [InlineData("Failed", "Succeeded", false)]
    [InlineData("Failed", "Failed", false)]
    public async Task Transaction_can_only_be_completed_once(string from, string to, bool allowed)
    {
        // As the app role, which may update all three columns.
        await using var session = await db.AsAppAsync();
        await session.ExecuteAsync(Rows.Transaction());
        if (from != "Pending")
        {
            Assert.Equal(1, await session.ExecuteAsync(Update(from)));
        }

        if (allowed)
        {
            Assert.Equal(1, await session.ExecuteAsync(Update(to)));
        }
        else
        {
            AssertError(await session.FailsAsync(Update(to)), "guard_transaction");
        }

        static string Update(string status) =>
            $"""
            UPDATE transactions SET status = '{status}',
                completed_at = {(status == "Pending" ? "NULL" : Now)},
                error_code = {(status == "Failed" ? "'E'" : "NULL")}
            """;
    }

    [Fact]
    public async Task Authorization_can_only_be_consumed_once()
    {
        await using var session = await db.AsAppAsync();
        await session.ExecuteAsync(Rows.PaymentAuthorization());

        AssertError(
            await session.FailsAsync("UPDATE payment_authorizations SET consumed_at = NULL"),
            "guard_payment_authorization");
        Assert.Equal(1, await session.ExecuteAsync("UPDATE payment_authorizations SET consumed_at = now()"));
        foreach (var value in new[] { "consumed_at", "now() + interval '1 second'", "NULL" })
        {
            AssertError(
                await session.FailsAsync($"UPDATE payment_authorizations SET consumed_at = {value}"),
                "guard_payment_authorization");
        }
    }

    // Combined with the allowed change, so only the other column can be the reason. Also
    // covers a column that a later migration might add.
    [Theory]
    [InlineData(
        "transactions", "status = 'Succeeded', completed_at = now()", "status,error_code,completed_at",
        "guard_transaction")]
    [InlineData(
        "payment_authorizations", "consumed_at = now()", "consumed_at", "guard_payment_authorization")]
    public async Task No_other_column_can_change(string table, string change, string mutable, string constraint)
    {
        await using var session = await db.AsMigratorAsync();
        await session.ExecuteAsync($"ALTER TABLE {table} ADD COLUMN added_later integer");
        await session.ExecuteAsync(table == "transactions"
            ? Rows.Transaction(("description", "'Rent'"))
            : Rows.PaymentAuthorization(("description", "'Rent'")));
        var columns = await session.QueryAsync(
            $"""
            SELECT attname || ' ' || atttypid::regtype FROM pg_attribute
            WHERE attrelid = '{table}'::regclass AND attnum > 0 AND NOT attisdropped
                AND attname <> ALL (string_to_array('{mutable}', ','))
            """);
        Assert.Contains("added_later integer", columns);

        foreach (var column in columns.Select(c => c.Split(' ', 2)))
        {
            var value = column[1] switch
            {
                "uuid" => NewId,
                "character varying" or "character" => "'x'",
                "numeric" or "smallint" => $"{column[0]} + 1",
                "integer" => "1",
                "bytea" => "''",
                "timestamp with time zone" => $"{column[0]} + interval '1 second'",
                _ => throw new InvalidOperationException($"No value for {column[1]}."),
            };
            AssertError(await session.FailsAsync($"UPDATE {table} SET {change}, {column[0]} = {value}"), constraint);
        }

        AssertError(await session.FailsAsync($"UPDATE {table} SET {change}, description = NULL"), constraint);
        Assert.Equal(1, await session.ExecuteAsync($"UPDATE {table} SET {change}"));
    }

    private static void AssertError(
        PostgresException error, string constraint, string sqlState = PostgresErrorCodes.CheckViolation) =>
        Assert.Equal((sqlState, constraint), (error.SqlState, error.ConstraintName));

    private async Task AssertRejectedAsync(string sql, string constraint)
    {
        await using var session = await db.AsMigratorAsync();

        AssertError(await session.FailsAsync(sql), constraint);
    }
}
