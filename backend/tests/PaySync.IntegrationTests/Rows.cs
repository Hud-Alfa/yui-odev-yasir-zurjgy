namespace PaySync.IntegrationTests;

/// <summary>
/// INSERT statements for valid rows. Overrides replace single columns with another SQL
/// literal, so a test changes only the value it is about.
/// </summary>
internal static class Rows
{
    public static string Customer(params (string Column, string Sql)[] overrides) => Insert(
        "customers",
        new()
        {
            ["id"] = $"'{MigratedDatabase.CustomerId}'",
            ["customer_number"] = "'1000000001'",
            ["first_name"] = "'Ada'",
            ["last_name"] = "'Yilmaz'",
            ["phone"] = "'+905551112233'",
            ["status"] = "'Active'",
            ["transaction_limit"] = "NULL",
            ["created_at"] = "now()",
            ["updated_at"] = "now()",
        },
        overrides);

    public static string NewCustomer(params (string Column, string Sql)[] overrides) =>
        Customer([("id", "gen_random_uuid()"), ("customer_number", "'1000000002'"), .. overrides]);

    public static string Account(params (string Column, string Sql)[] overrides) => Insert(
        "accounts",
        new()
        {
            ["id"] = $"'{MigratedDatabase.AccountId}'",
            ["account_number"] = "'100000000001'",
            ["kind"] = "'Customer'",
            ["customer_id"] = $"'{MigratedDatabase.CustomerId}'",
            ["currency"] = "'TRY'",
            ["balance"] = "0",
            ["status"] = "'Active'",
            ["version"] = "0",
            ["created_at"] = "now()",
            ["updated_at"] = "now()",
            ["closed_at"] = "NULL",
        },
        overrides);

    public static string NewAccount(params (string Column, string Sql)[] overrides) =>
        Account([("id", "gen_random_uuid()"), ("account_number", "'100000000002'"), .. overrides]);

    public static string NewSystemAccount(params (string Column, string Sql)[] overrides) =>
        NewAccount([
            ("account_number", "'000000000002'"), ("kind", "'System'"), ("customer_id", "NULL"),
            ("balance", "NULL"), ("version", "NULL"), .. overrides]);

    /// <summary>The customer of <see cref="Customer"/>.</summary>
    public static string User(params (string Column, string Sql)[] overrides) => Insert(
        "users",
        new()
        {
            ["id"] = $"'{MigratedDatabase.UserId}'",
            ["customer_id"] = $"'{MigratedDatabase.CustomerId}'",
            ["role"] = "'Customer'",
            ["user_name"] = "'ada@example.test'",
            ["normalized_user_name"] = "'ADA@EXAMPLE.TEST'",
            ["email"] = "'ada@example.test'",
            ["normalized_email"] = "'ADA@EXAMPLE.TEST'",
            ["email_confirmed"] = "false",
            ["password_hash"] = "'hash'",
            ["security_stamp"] = "'stamp'",
            ["concurrency_stamp"] = "'stamp'",
            ["phone_number"] = "NULL",
            ["phone_number_confirmed"] = "false",
            ["two_factor_enabled"] = "false",
            ["lockout_end"] = "NULL",
            ["lockout_enabled"] = "true",
            ["access_failed_count"] = "0",
        },
        overrides);

    public static string NewAdmin(params (string Column, string Sql)[] overrides) =>
        User([
            ("id", "gen_random_uuid()"), ("customer_id", "NULL"), ("role", "'Admin'"),
            ("user_name", "'admin@example.test'"), ("normalized_user_name", "'ADMIN@EXAMPLE.TEST'"),
            ("email", "'admin@example.test'"), ("normalized_email", "'ADMIN@EXAMPLE.TEST'"), .. overrides]);

    public static string Session(params (string Column, string Sql)[] overrides) => Insert(
        "sessions",
        new()
        {
            ["id"] = "gen_random_uuid()",
            ["user_id"] = $"'{MigratedDatabase.UserId}'",
            ["created_at"] = "now()",
            ["expires_at"] = "now() + interval '30 minutes'",
            ["revoked_at"] = "NULL",
            ["revocation_reason"] = "NULL",
        },
        overrides);

    public static string VerificationCode(params (string Column, string Sql)[] overrides) => Insert(
        "verification_codes",
        new()
        {
            ["id"] = "gen_random_uuid()",
            ["user_id"] = $"'{MigratedDatabase.UserId}'",
            ["purpose"] = "'EmailVerification'",
            ["code_hash"] = "decode(repeat('00', 32), 'hex')",
            ["code_key_id"] = "'key-1'",
            ["failed_attempts"] = "0",
            ["created_at"] = "now()",
            ["expires_at"] = "now() + interval '10 minutes'",
            ["consumed_at"] = "NULL",
            ["invalidated_at"] = "NULL",
        },
        overrides);

    /// <summary>The row of a customer who has not set a PIN yet.</summary>
    public static string PinCredential(params (string Column, string Sql)[] overrides) => Insert(
        "pin_credentials",
        new()
        {
            ["user_id"] = $"'{MigratedDatabase.UserId}'",
            ["pin_hash"] = "NULL",
            ["pin_key_id"] = "NULL",
            ["failed_attempts"] = "0",
            ["locked_at"] = "NULL",
            ["changed_at"] = "NULL",
        },
        overrides);

    public static string AuditLog(params (string Column, string Sql)[] overrides) => Insert(
        "audit_logs",
        new()
        {
            ["id"] = "gen_random_uuid()",
            ["occurred_at"] = "now()",
            ["actor_user_id"] = $"'{MigratedDatabase.UserId}'",
            ["action"] = "'Test'",
            ["entity_type"] = "NULL",
            ["entity_id"] = "NULL",
            ["details"] = "NULL",
            ["trace_id"] = "'trace'",
            ["client_ip"] = "NULL",
        },
        overrides);

    /// <summary>A withdrawal that can still be confirmed.</summary>
    public static string PaymentAuthorization(params (string Column, string Sql)[] overrides) => Insert(
        "payment_authorizations",
        new()
        {
            ["id"] = "gen_random_uuid()",
            ["user_id"] = $"'{MigratedDatabase.UserId}'",
            ["type"] = "'Withdrawal'",
            ["source_account_id"] = $"'{MigratedDatabase.AccountId}'",
            ["destination_account_id"] = "NULL",
            ["recipient_masked_name"] = "NULL",
            ["amount"] = "100.00",
            ["currency"] = "'TRY'",
            ["description"] = "NULL",
            ["details_hash"] = "decode(repeat('00', 32), 'hex')",
            ["hash_version"] = "1",
            ["created_at"] = "now()",
            ["expires_at"] = "now() + interval '5 minutes'",
            ["consumed_at"] = "NULL",
        },
        overrides);

    /// <summary>A pending deposit.</summary>
    public static string Transaction(params (string Column, string Sql)[] overrides) => Insert(
        "transactions",
        new()
        {
            ["id"] = "gen_random_uuid()",
            ["reference_number"] = "'TRX-20261201-' || upper(translate(left(gen_random_uuid()::text, 13), '-', ''))",
            ["type"] = "'Deposit'",
            ["status"] = "'Pending'",
            ["initiated_by_user_id"] = $"'{MigratedDatabase.UserId}'",
            ["authorization_id"] = "NULL",
            ["idempotency_key"] = "gen_random_uuid()::text",
            ["request_hash"] = "decode(repeat('00', 32), 'hex')",
            ["hash_version"] = "1",
            ["source_account_id"] = "NULL",
            ["destination_account_id"] = $"'{MigratedDatabase.AccountId}'",
            ["amount"] = "100.00",
            ["currency"] = "'TRY'",
            ["description"] = "NULL",
            ["error_code"] = "NULL",
            ["created_at"] = "now()",
            ["completed_at"] = "NULL",
        },
        overrides);

    /// <summary>The customer's half of a deposit. It needs a transaction.</summary>
    public static string LedgerEntry(params (string Column, string Sql)[] overrides) => Insert(
        "ledger_entries",
        new()
        {
            ["id"] = "gen_random_uuid()",
            ["transaction_id"] = "gen_random_uuid()",
            ["account_id"] = $"'{MigratedDatabase.AccountId}'",
            ["direction"] = "'Credit'",
            ["amount"] = "100.00",
            ["balance_after"] = "100.00",
            ["account_version"] = "1",
            ["posted_at"] = "now()",
        },
        overrides);

    private static string Insert(
        string table, Dictionary<string, string> values, (string Column, string Sql)[] overrides)
    {
        foreach (var (column, sql) in overrides)
        {
            // A misspelled column would otherwise fail in the database for the wrong reason.
            Assert.Contains(column, values.Keys);
            values[column] = sql;
        }

        return $"INSERT INTO {table} ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)})";
    }
}
