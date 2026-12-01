using Npgsql;

namespace PaySync.IntegrationTests;

public class DatabaseRoleTests(MigratedDatabase db) : IClassFixture<MigratedDatabase>
{
    [Fact]
    public async Task App_can_insert_and_read()
    {
        await using var session = await db.AsAppAsync();

        Assert.Equal(1, await session.ExecuteAsync(Rows.NewCustomer()));
        Assert.Equal(1, await session.ExecuteAsync(Rows.NewAccount()));
        Assert.Equal(["2"], await session.QueryAsync("SELECT count(*) FROM customers"));
        // Includes the system account.
        Assert.Equal(["3"], await session.QueryAsync("SELECT count(*) FROM accounts"));
    }

    // Walks the real column list, so a column added later is covered as forbidden by default.
    [Theory]
    [InlineData(
        "customers", MigratedDatabase.CustomerId,
        "first_name,last_name,phone,status,transaction_limit,updated_at")]
    [InlineData("accounts", MigratedDatabase.AccountId, "balance,closed_at,status,updated_at,version")]
    [InlineData(
        "users", MigratedDatabase.UserId,
        "access_failed_count,concurrency_stamp,email_confirmed,lockout_enabled,lockout_end,password_hash,"
        + "phone_number,phone_number_confirmed,security_stamp,two_factor_enabled")]
    [InlineData("user_claims", null, "")]
    [InlineData("user_logins", null, "")]
    [InlineData("user_tokens", null, "")]
    [InlineData("sessions", null, "revocation_reason,revoked_at")]
    [InlineData("verification_codes", null, "consumed_at,failed_attempts,invalidated_at")]
    [InlineData("pin_credentials", null, "changed_at,failed_attempts,locked_at,pin_hash,pin_key_id")]
    [InlineData("audit_logs", null, "")]
    [InlineData("ledger_entries", null, "")]
    public async Task App_can_update_only_the_allowed_columns(string table, string? id, string allowed)
    {
        await using var session = await db.AsAppAsync();
        // Without an id the table needs exactly one row, unless no column may be updated.
        var where = id is null ? "true" : $"id = '{id}'";
        await session.ExecuteAsync(Rows.VerificationCode());
        await session.ExecuteAsync(Rows.PinCredential());
        var columns = await session.QueryAsync(
            $"""
            SELECT attname::text FROM pg_attribute
            WHERE attrelid = '{table}'::regclass AND attnum > 0 AND NOT attisdropped
            ORDER BY attname::text COLLATE "C"
            """);
        var allowedColumns = allowed.Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.NotEmpty(columns);
        Assert.Equal(allowedColumns, columns.Intersect(allowedColumns));

        foreach (var column in columns)
        {
            var update = $"UPDATE {table} SET {column} = {column} WHERE {where}";
            if (allowedColumns.Contains(column))
            {
                Assert.Equal(1, await session.ExecuteAsync(update));
            }
            else
            {
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await session.FailsAsync(update)).SqlState);
            }
        }
    }

    // A trigger rejects an update that changes nothing here, so this one matches no row.
    // PostgreSQL checks the privileges anyway.
    [Theory]
    [InlineData("payment_authorizations", "consumed_at")]
    [InlineData("transactions", "completed_at,error_code,status")]
    public async Task App_can_update_only_the_allowed_payment_columns(string table, string allowed)
    {
        await using var session = await db.AsAppAsync();
        var columns = await session.QueryAsync(
            $"""
            SELECT attname::text FROM pg_attribute
            WHERE attrelid = '{table}'::regclass AND attnum > 0 AND NOT attisdropped
            ORDER BY attname::text COLLATE "C"
            """);
        var allowedColumns = allowed.Split(',');
        Assert.Equal(allowedColumns, columns.Intersect(allowedColumns));

        foreach (var column in columns)
        {
            var update = $"UPDATE {table} SET {column} = {column} WHERE false";
            if (allowedColumns.Contains(column))
            {
                Assert.Equal(0, await session.ExecuteAsync(update));
            }
            else
            {
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await session.FailsAsync(update)).SqlState);
            }
        }
    }

    [Theory]
    [InlineData("UPDATE ledger_entries SET amount = 1")]
    [InlineData("DELETE FROM ledger_entries")]
    [InlineData("TRUNCATE ledger_entries")]
    [InlineData("UPDATE transactions SET amount = 1")]
    [InlineData("DELETE FROM transactions")]
    [InlineData("TRUNCATE transactions CASCADE")]
    [InlineData("UPDATE payment_authorizations SET amount = 1")]
    [InlineData("DELETE FROM payment_authorizations")]
    [InlineData("TRUNCATE payment_authorizations CASCADE")]
    [InlineData("ALTER TABLE ledger_entries DISABLE TRIGGER ALL")]
    [InlineData("DROP TRIGGER check_transaction_posting ON transactions")]
    [InlineData("DROP FUNCTION check_transaction_posting() CASCADE")]
    [InlineData("SET session_replication_role = replica")]
    public async Task App_is_denied_on_payment_tables(string sql)
    {
        await using var session = await db.AsAppAsync();

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await session.FailsAsync(sql)).SqlState);
    }

    [Theory]
    [InlineData("customers", "FOR SHARE")]
    [InlineData("customers", "FOR NO KEY UPDATE")]
    [InlineData("accounts", "FOR SHARE")]
    [InlineData("accounts", "FOR NO KEY UPDATE")]
    [InlineData("users", "FOR NO KEY UPDATE")]
    [InlineData("sessions", "FOR NO KEY UPDATE")]
    public async Task App_can_lock_rows(string table, string locking)
    {
        await using var session = await db.AsAppAsync();

        Assert.NotEmpty(await session.QueryAsync($"SELECT id FROM {table} {locking}"));
    }

    [Fact]
    public async Task App_can_insert_and_read_identity_rows()
    {
        await using var session = await db.AsAppAsync();

        Assert.Equal(1, await session.ExecuteAsync(Rows.NewAdmin()));
        Assert.Equal(1, await session.ExecuteAsync(Rows.Session()));
        Assert.Equal(1, await session.ExecuteAsync(Rows.VerificationCode()));
        Assert.Equal(1, await session.ExecuteAsync(Rows.PinCredential()));
        Assert.Equal(1, await session.ExecuteAsync(Rows.AuditLog()));
        Assert.Equal(["2 2 1 1 2 0 0 0"], await session.QueryAsync(
            """
            SELECT concat_ws(' ', (SELECT count(*) FROM users), (SELECT count(*) FROM sessions),
                (SELECT count(*) FROM verification_codes), (SELECT count(*) FROM pin_credentials),
                (SELECT count(*) FROM audit_logs), (SELECT count(*) FROM user_claims),
                (SELECT count(*) FROM user_logins), (SELECT count(*) FROM user_tokens))
            """));
    }

    // The app role has no UPDATE or DELETE privilege here, so this shows what stops the owner.
    [Theory]
    [InlineData("UPDATE audit_logs SET action = 'x'")]
    [InlineData("UPDATE audit_logs SET action = 'x' WHERE false")]
    [InlineData("DELETE FROM audit_logs")]
    [InlineData("TRUNCATE audit_logs")]
    public async Task Audit_records_cannot_be_changed_even_by_the_owner(string sql)
    {
        await using var session = await db.AsMigratorAsync();

        var error = await session.FailsAsync(sql);

        Assert.Equal((PostgresErrorCodes.CheckViolation, "reject_mutation"), (error.SqlState, error.ConstraintName));
    }

    [Theory]
    [InlineData("UPDATE audit_logs SET action = 'x'")]
    [InlineData("DELETE FROM audit_logs")]
    [InlineData("TRUNCATE audit_logs")]
    [InlineData("ALTER TABLE audit_logs DISABLE TRIGGER reject_mutation")]
    [InlineData("DROP TRIGGER reject_mutation ON audit_logs")]
    [InlineData("DROP FUNCTION reject_mutation() CASCADE")]
    [InlineData("UPDATE users SET role = 'Admin', customer_id = NULL")]
    [InlineData("UPDATE users SET email = 'x', normalized_email = 'X'")]
    [InlineData("DELETE FROM users")]
    [InlineData("TRUNCATE users CASCADE")]
    [InlineData("INSERT INTO user_claims (user_id, claim_type) SELECT id, 'role' FROM users")]
    [InlineData("INSERT INTO user_logins (login_provider, provider_key, user_id) SELECT 'x', 'x', id FROM users")]
    [InlineData("INSERT INTO user_tokens (user_id, login_provider, name) SELECT id, 'x', 'x' FROM users")]
    [InlineData("DELETE FROM user_claims")]
    [InlineData("DELETE FROM user_logins")]
    [InlineData("DELETE FROM user_tokens")]
    [InlineData("UPDATE sessions SET expires_at = expires_at + interval '1 day'")]
    [InlineData("DELETE FROM sessions")]
    [InlineData("TRUNCATE sessions")]
    [InlineData("DELETE FROM verification_codes")]
    [InlineData("TRUNCATE verification_codes")]
    [InlineData("DELETE FROM pin_credentials")]
    [InlineData("TRUNCATE pin_credentials")]
    public async Task App_is_denied_on_identity_tables(string sql)
    {
        await using var session = await db.AsAppAsync();

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await session.FailsAsync(sql)).SqlState);
    }

    [Theory]
    [InlineData("DELETE FROM customers")]
    [InlineData("DELETE FROM accounts")]
    [InlineData("TRUNCATE accounts")]
    [InlineData("TRUNCATE customers, accounts")]
    [InlineData("CREATE TABLE intruder (id int)")]
    [InlineData("CREATE TEMP TABLE intruder (id int)")]
    [InlineData("CREATE SCHEMA intruder")]
    [InlineData("CREATE FUNCTION intruder() RETURNS int LANGUAGE sql AS 'SELECT 1'")]
    [InlineData("CREATE INDEX intruder ON accounts (status)")]
    [InlineData("ALTER TABLE customers ADD COLUMN intruder int")]
    [InlineData("ALTER TABLE accounts ADD COLUMN intruder int")]
    [InlineData("ALTER TABLE accounts DISABLE TRIGGER guard_closed_account")]
    [InlineData("DROP TRIGGER guard_closed_account ON accounts")]
    [InlineData("DROP FUNCTION guard_closed_account() CASCADE")]
    [InlineData("DROP TABLE accounts")]
    [InlineData("DROP TABLE customers CASCADE")]
    [InlineData("""SELECT * FROM "__EFMigrationsHistory" """)]
    [InlineData("""INSERT INTO "__EFMigrationsHistory" VALUES ('x', 'x')""")]
    [InlineData("""UPDATE "__EFMigrationsHistory" SET "ProductVersion" = 'x'""")]
    [InlineData("""DELETE FROM "__EFMigrationsHistory" """)]
    [InlineData("""TRUNCATE "__EFMigrationsHistory" """)]
    [InlineData("""DROP TABLE "__EFMigrationsHistory" """)]
    [InlineData("SET ROLE paysync_migrator")]
    public async Task App_is_denied(string sql)
    {
        await using var session = await db.AsAppAsync();

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await session.FailsAsync(sql)).SqlState);
    }

    [Theory]
    [InlineData("CREATE ROLE intruder")]
    [InlineData("CREATE SCHEMA intruder")]
    [InlineData("CREATE TEMP TABLE intruder (id int)")]
    [InlineData("SET ROLE paysync_app")]
    public async Task Migrator_is_denied(string sql)
    {
        await using var session = await db.AsMigratorAsync();

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await session.FailsAsync(sql)).SqlState);
    }

    [Theory]
    [InlineData("PAYSYNC_TEST_MIGRATOR_CONNECTION", "postgres")]
    [InlineData("PAYSYNC_TEST_MIGRATOR_CONNECTION", "template1")]
    [InlineData("PAYSYNC_TEST_APP_CONNECTION", "postgres")]
    [InlineData("PAYSYNC_TEST_APP_CONNECTION", "template1")]
    public async Task Roles_cannot_connect_to_the_maintenance_databases(string variable, string database)
    {
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionTo(database, variable));

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => connection.OpenAsync(TestContext.Current.CancellationToken));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task Roles_can_log_in_but_have_no_special_attributes_or_memberships()
    {
        await using var session = await db.AsMigratorAsync();

        Assert.Equal(
            ["paysync_app", "paysync_migrator"],
            await session.QueryAsync(
                """
                SELECT rolname::text FROM pg_roles
                WHERE rolname IN ('paysync_app', 'paysync_migrator') AND rolcanlogin
                    AND NOT (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)
                ORDER BY 1
                """));
        Assert.Empty(await session.QueryAsync(
            """
            SELECT member::regrole::text FROM pg_auth_members
            WHERE member::regrole::text LIKE 'paysync%' OR roleid::regrole::text LIKE 'paysync%'
            """));
    }

    [Fact]
    public async Task Public_has_no_privileges_on_the_database_schema_tables_or_trigger_function()
    {
        await using var session = await db.AsMigratorAsync();

        Assert.Empty(await session.QueryAsync(
            """
            SELECT 'database ' || a.privilege_type
            FROM pg_database d, aclexplode(coalesce(d.datacl, acldefault('d', d.datdba))) a
            WHERE d.datname IN (current_database(), 'postgres', 'template1') AND a.grantee = 0
            UNION ALL
            SELECT 'schema ' || a.privilege_type
            FROM pg_namespace n, aclexplode(coalesce(n.nspacl, acldefault('n', n.nspowner))) a
            WHERE n.nspname = 'public' AND a.grantee = 0
            UNION ALL
            SELECT c.relname || ' ' || a.privilege_type
            FROM pg_class c, aclexplode(coalesce(c.relacl, acldefault('r', c.relowner))) a
            WHERE c.relnamespace = 'public'::regnamespace AND c.relkind = 'r' AND a.grantee = 0
            UNION ALL
            SELECT p.proname || ' ' || a.privilege_type
            FROM pg_proc p, aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a
            WHERE p.pronamespace = 'public'::regnamespace AND a.grantee = 0
            """));
    }
}
