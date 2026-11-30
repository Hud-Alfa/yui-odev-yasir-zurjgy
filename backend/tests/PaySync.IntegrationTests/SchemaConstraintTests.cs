using Npgsql;

namespace PaySync.IntegrationTests;

// Raw SQL as the table owner, so nothing but the database can reject a row. Each rejection
// checks the SQLSTATE and the constraint name, so it cannot pass for another reason.
public class SchemaConstraintTests(MigratedDatabase db) : IClassFixture<MigratedDatabase>
{
    private static readonly string[] CustomerNotNull =
        ["id", "customer_number", "first_name", "last_name", "status", "created_at", "updated_at"];

    private static readonly string[] AccountNotNull =
        ["id", "account_number", "kind", "currency", "status", "created_at", "updated_at"];

    [Theory]
    [InlineData("phone", "NULL")]
    [InlineData("phone", "'+12345678'")]
    [InlineData("phone", "'+123456789012345'")]
    [InlineData("transaction_limit", "NULL")]
    [InlineData("transaction_limit", "0.01")]
    [InlineData("transaction_limit", "99999999999999999.99")]
    [InlineData("customer_number", "'9999999999'")]
    [InlineData("status", "'PendingApproval'")]
    [InlineData("status", "'Rejected'")]
    [InlineData("status", "'Suspended'")]
    public async Task Customer_accepts(string column, string sql)
    {
        await using var session = await db.AsMigratorAsync();

        Assert.Equal(1, await session.ExecuteAsync(Rows.NewCustomer((column, sql))));
    }

    [Theory]
    [InlineData("customer_number", "'0000000001'", "ck_customers_customer_number")]
    [InlineData("customer_number", "'100000000'", "ck_customers_customer_number")]
    [InlineData("customer_number", "'10000000a0'", "ck_customers_customer_number")]
    [InlineData("customer_number", "'100000000٣'", "ck_customers_customer_number")]
    [InlineData("first_name", "''", "ck_customers_first_name")]
    [InlineData("first_name", "'   '", "ck_customers_first_name")]
    [InlineData("last_name", "''", "ck_customers_last_name")]
    [InlineData("last_name", "'   '", "ck_customers_last_name")]
    [InlineData("phone", "''", "ck_customers_phone")]
    [InlineData("phone", "'905551112233'", "ck_customers_phone")]
    [InlineData("phone", "'+0905551112233'", "ck_customers_phone")]
    [InlineData("phone", "'+1234567'", "ck_customers_phone")]
    [InlineData("status", "'Closed'", "ck_customers_status")]
    [InlineData("transaction_limit", "0", "ck_customers_transaction_limit")]
    [InlineData("transaction_limit", "-0.01", "ck_customers_transaction_limit")]
    [InlineData("transaction_limit", "'NaN'", "ck_customers_transaction_limit")]
    public async Task Customer_check_rejects(string column, string sql, string constraint)
    {
        await using var session = await db.AsMigratorAsync();

        AssertError(await session.FailsAsync(Rows.NewCustomer((column, sql))), PostgresErrorCodes.CheckViolation, constraint);
    }

    [Theory]
    [InlineData("id", $"'{MigratedDatabase.CustomerId}'", "pk_customers")]
    [InlineData("customer_number", "'1000000001'", "uq_customers_customer_number")]
    public async Task Customer_key_rejects_duplicates(string column, string sql, string constraint)
    {
        await using var session = await db.AsMigratorAsync();

        AssertError(await session.FailsAsync(Rows.NewCustomer((column, sql))), PostgresErrorCodes.UniqueViolation, constraint);
    }

    [Theory]
    [InlineData("customer_number", "'10000000010'")]
    [InlineData("first_name", "repeat('a', 101)")]
    [InlineData("last_name", "repeat('a', 101)")]
    [InlineData("phone", "'+1234567890123456'")]
    public async Task Customer_rejects_values_that_are_too_long(string column, string sql)
    {
        await using var session = await db.AsMigratorAsync();

        var error = await session.FailsAsync(Rows.NewCustomer((column, sql)));

        Assert.Equal(PostgresErrorCodes.StringDataRightTruncation, error.SqlState);
    }

    [Theory]
    [InlineData("account_number", "'000000000002'")]
    [InlineData("balance", "99999999999999999.99")]
    [InlineData("status", "'Passive'")]
    public async Task Account_accepts(string column, string sql)
    {
        await using var session = await db.AsMigratorAsync();

        Assert.Equal(1, await session.ExecuteAsync(Rows.NewAccount((column, sql))));
    }

    [Theory]
    [InlineData("account_number", "'10000000000'", "ck_accounts_account_number")]
    [InlineData("account_number", "'10000000000a'", "ck_accounts_account_number")]
    [InlineData("account_number", "'10000000000٣'", "ck_accounts_account_number")]
    [InlineData("kind", "'Other'", "ck_accounts_kind")]
    [InlineData("currency", "'USD'", "ck_accounts_currency")]
    [InlineData("status", "'Frozen'", "ck_accounts_status")]
    [InlineData("customer_id", "NULL", "ck_accounts_kind_fields")]
    [InlineData("balance", "NULL", "ck_accounts_kind_fields")]
    [InlineData("balance", "-0.01", "ck_accounts_kind_fields")]
    [InlineData("balance", "'NaN'", "ck_accounts_kind_fields")]
    [InlineData("version", "NULL", "ck_accounts_kind_fields")]
    [InlineData("version", "-1", "ck_accounts_kind_fields")]
    public async Task Customer_account_check_rejects(string column, string sql, string constraint)
    {
        await using var session = await db.AsMigratorAsync();

        AssertError(await session.FailsAsync(Rows.NewAccount((column, sql))), PostgresErrorCodes.CheckViolation, constraint);
    }

    [Theory]
    [InlineData("customer_id", $"'{MigratedDatabase.CustomerId}'")]
    [InlineData("balance", "0")]
    [InlineData("version", "0")]
    [InlineData("status", "'Passive'")]
    public async Task System_account_check_rejects(string column, string sql)
    {
        await using var session = await db.AsMigratorAsync();

        AssertError(
            await session.FailsAsync(Rows.NewSystemAccount((column, sql))),
            PostgresErrorCodes.CheckViolation,
            "ck_accounts_kind_fields");
    }

    // The trigger only guards rows that are already closed, so ck_accounts_kind_fields is
    // what keeps a system account from being closed. ck_accounts_closure is dropped first
    // because it would reject the same row; the rollback brings it back.
    [Fact]
    public async Task System_account_cannot_be_closed()
    {
        await using var session = await db.AsMigratorAsync();
        await session.ExecuteAsync("ALTER TABLE accounts DROP CONSTRAINT ck_accounts_closure");

        var error = await session.FailsAsync(
            $"UPDATE accounts SET status = 'Closed', closed_at = now() WHERE id = '{MigratedDatabase.SystemAccountId}'");

        AssertError(error, PostgresErrorCodes.CheckViolation, "ck_accounts_kind_fields");
    }

    [Theory]
    [InlineData("'Closed'", "0", "NULL")]
    [InlineData("'Closed'", "0.01", "now()")]
    [InlineData("'Closed'", "NULL", "now()")]
    [InlineData("'Active'", "0", "now()")]
    [InlineData("'Passive'", "0", "now()")]
    public async Task Closure_check_rejects(string status, string balance, string closedAt)
    {
        await using var session = await db.AsMigratorAsync();

        var error = await session.FailsAsync(
            Rows.NewAccount(("status", status), ("balance", balance), ("closed_at", closedAt)));

        AssertError(error, PostgresErrorCodes.CheckViolation, "ck_accounts_closure");
    }

    [Theory]
    [InlineData("id", $"'{MigratedDatabase.AccountId}'", "pk_accounts")]
    [InlineData("account_number", "'100000000001'", "uq_accounts_account_number")]
    public async Task Account_key_rejects_duplicates(string column, string sql, string constraint)
    {
        await using var session = await db.AsMigratorAsync();

        AssertError(await session.FailsAsync(Rows.NewAccount((column, sql))), PostgresErrorCodes.UniqueViolation, constraint);
    }

    [Fact]
    public async Task Only_system_accounts_are_unique_per_currency()
    {
        await using var session = await db.AsMigratorAsync();

        // A second customer account in TRY is fine, so the index really is partial.
        Assert.Equal(1, await session.ExecuteAsync(Rows.NewAccount()));
        AssertError(
            await session.FailsAsync(Rows.NewSystemAccount()),
            PostgresErrorCodes.UniqueViolation,
            "uq_accounts_system_currency");
    }

    [Fact]
    public async Task Account_needs_an_existing_customer()
    {
        await using var session = await db.AsMigratorAsync();

        AssertError(
            await session.FailsAsync(Rows.NewAccount(("customer_id", "gen_random_uuid()"))),
            PostgresErrorCodes.ForeignKeyViolation,
            "fk_accounts_customers_customer_id");
    }

    [Fact]
    public async Task Customer_with_an_account_cannot_be_deleted()
    {
        await using var session = await db.AsMigratorAsync();

        var error = await session.FailsAsync($"DELETE FROM customers WHERE id = '{MigratedDatabase.CustomerId}'");

        // RESTRICT has its own SQLSTATE since PostgreSQL 18; NO ACTION would give 23503.
        AssertError(error, PostgresErrorCodes.RestrictViolation, "fk_accounts_customers_customer_id");
        Assert.Equal(["r"], await session.QueryAsync(
            "SELECT confdeltype::text FROM pg_constraint WHERE contype = 'f' AND conname = 'fk_accounts_customers_customer_id'"));
    }

    [Fact]
    public async Task Required_columns_reject_null_and_no_column_has_a_default()
    {
        await using var session = await db.AsMigratorAsync();

        foreach (var (table, required) in new[] { ("customers", CustomerNotNull), ("accounts", AccountNotNull) })
        {
            foreach (var column in required)
            {
                var row = table == "customers" ? Rows.NewCustomer((column, "NULL")) : Rows.NewAccount((column, "NULL"));
                var error = await session.FailsAsync(row);
                Assert.Equal(PostgresErrorCodes.NotNullViolation, error.SqlState);
                Assert.Equal(column, error.ColumnName);
            }

            Assert.Equal(required.Order(), await session.QueryAsync(
                $"""
                SELECT attname::text FROM pg_attribute
                WHERE attrelid = '{table}'::regclass AND attnum > 0 AND NOT attisdropped AND attnotnull
                ORDER BY attname::text COLLATE "C"
                """));
            Assert.Empty(await session.QueryAsync($"SELECT adnum FROM pg_attrdef WHERE adrelid = '{table}'::regclass"));
        }
    }

    [Fact]
    public async Task Closed_account_cannot_be_updated()
    {
        await using var session = await db.AsMigratorAsync();
        const string target = $"WHERE id = '{MigratedDatabase.AccountId}'";

        // Closing is allowed; any later update is not, even one that changes nothing.
        Assert.Equal(1, await session.ExecuteAsync(
            $"UPDATE accounts SET status = 'Closed', closed_at = now() {target}"));

        foreach (var change in new[] { "status = 'Active', closed_at = NULL", "updated_at = updated_at" })
        {
            AssertError(
                await session.FailsAsync($"UPDATE accounts SET {change} {target}"),
                PostgresErrorCodes.CheckViolation,
                "guard_closed_account");
        }
    }

    [Fact]
    public async Task Open_account_can_be_updated()
    {
        await using var session = await db.AsMigratorAsync();

        Assert.Equal(1, await session.ExecuteAsync(
            $"UPDATE accounts SET balance = 10.50, version = version + 1 WHERE id = '{MigratedDatabase.AccountId}'"));
    }

    // The app role may update both columns, so only the checks can stop it.
    [Theory]
    [InlineData("customers", "transaction_limit", MigratedDatabase.CustomerId, "ck_customers_transaction_limit")]
    [InlineData("accounts", "balance", MigratedDatabase.AccountId, "ck_accounts_kind_fields")]
    public async Task App_cannot_update_to_nan(string table, string column, string id, string constraint)
    {
        await using var session = await db.AsAppAsync();

        AssertError(
            await session.FailsAsync($"UPDATE {table} SET {column} = 'NaN' WHERE id = '{id}'"),
            PostgresErrorCodes.CheckViolation,
            constraint);
    }

    // Guards the list above: a new constraint or index must come with its own test.
    [Fact]
    public async Task Constraints_and_indexes_are_exactly_the_expected_ones()
    {
        await using var session = await db.AsMigratorAsync();

        Assert.Equal(
            [
                "ck_accounts_account_number", "ck_accounts_closure", "ck_accounts_currency", "ck_accounts_kind",
                "ck_accounts_kind_fields", "ck_accounts_status", "ck_customers_customer_number",
                "ck_customers_first_name", "ck_customers_last_name", "ck_customers_phone", "ck_customers_status",
                "ck_customers_transaction_limit", "fk_accounts_customers_customer_id", "pk_accounts", "pk_customers",
            ],
            await session.QueryAsync(
                """
                SELECT conname::text FROM pg_constraint
                WHERE conrelid IN ('customers'::regclass, 'accounts'::regclass) AND contype <> 'n'
                ORDER BY conname::text COLLATE "C"
                """));

        Assert.Equal(
            [
                "CREATE INDEX ix_accounts_customer_id_created_at_id ON public.accounts USING btree (customer_id, created_at, id)",
                "CREATE INDEX ix_customers_status_created_at_id ON public.customers USING btree (status, created_at, id)",
                "CREATE UNIQUE INDEX pk_accounts ON public.accounts USING btree (id)",
                "CREATE UNIQUE INDEX pk_customers ON public.customers USING btree (id)",
                "CREATE UNIQUE INDEX uq_accounts_account_number ON public.accounts USING btree (account_number)",
                "CREATE UNIQUE INDEX uq_accounts_system_currency ON public.accounts USING btree (currency) WHERE ((kind)::text = 'System'::text)",
                "CREATE UNIQUE INDEX uq_customers_customer_number ON public.customers USING btree (customer_number)",
            ],
            await session.QueryAsync(
                """
                SELECT indexdef FROM pg_indexes WHERE schemaname = 'public' AND tablename IN ('customers', 'accounts')
                ORDER BY indexname::text COLLATE "C"
                """));
    }

    private static void AssertError(PostgresException error, string sqlState, string constraint) =>
        Assert.Equal((sqlState, constraint), (error.SqlState, error.ConstraintName));
}
