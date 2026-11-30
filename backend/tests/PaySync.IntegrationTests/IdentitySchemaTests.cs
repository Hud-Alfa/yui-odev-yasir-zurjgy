using Npgsql;

namespace PaySync.IntegrationTests;

// Raw SQL as the table owner, like SchemaConstraintTests. A check passes on NULL, so every
// branch that mixes NULL and values is tried.
public class IdentitySchemaTests(MigratedDatabase db) : IClassFixture<MigratedDatabase>
{
    private const string Now = "now()";
    private const string Customer = $"'{MigratedDatabase.CustomerId}'";

    public static TheoryData<string, string[]> NotNullColumns => new()
    {
        {
            "users",
            [
                "id", "role", "user_name", "normalized_user_name", "email", "normalized_email", "email_confirmed",
                "password_hash", "security_stamp", "concurrency_stamp", "phone_number_confirmed",
                "two_factor_enabled", "lockout_enabled", "access_failed_count",
            ]
        },
        { "sessions", ["id", "user_id", "created_at", "expires_at"] },
        {
            "verification_codes",
            ["id", "user_id", "purpose", "code_hash", "code_key_id", "failed_attempts", "created_at", "expires_at"]
        },
        { "pin_credentials", ["user_id", "failed_attempts"] },
        { "audit_logs", ["id", "occurred_at", "action", "trace_id"] },
    };

    [Theory]
    [MemberData(nameof(NotNullColumns))]
    public async Task Only_these_columns_are_required(string table, string[] expected)
    {
        await using var session = await db.AsMigratorAsync();

        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            (await session.QueryAsync(
                $"""
                SELECT attname::text FROM pg_attribute
                WHERE attrelid = '{table}'::regclass AND attnum > 0 AND NOT attisdropped AND attnotnull
                """)).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("NULL", "NULL")]
    [InlineData(Now, "'Logout'")]
    public async Task Session_accepts(string revokedAt, string reason)
    {
        await using var session = await db.AsMigratorAsync();

        Assert.Equal(1, await session.ExecuteAsync(
            Rows.Session(("revoked_at", revokedAt), ("revocation_reason", reason))));
    }

    [Theory]
    [InlineData(Now, "NULL")]
    [InlineData("NULL", "'Logout'")]
    [InlineData("NULL", "'Other'")]
    [InlineData(Now, "'Other'")]
    [InlineData(Now, "''")]
    public async Task Session_revocation_rejects(string revokedAt, string reason)
    {
        await AssertRejectedAsync(
            Rows.Session(("revoked_at", revokedAt), ("revocation_reason", reason)), "ck_sessions_revocation");
    }

    [Theory]
    [InlineData(Now)]
    [InlineData("now() - interval '1 second'")]
    public async Task Expiry_must_be_after_creation(string expiresAt)
    {
        await AssertRejectedAsync(Rows.Session(("expires_at", expiresAt)), "ck_sessions_expires_at");
        await AssertRejectedAsync(Rows.VerificationCode(("expires_at", expiresAt)), "ck_verification_codes_expires_at");
    }

    [Theory]
    [InlineData("'Customer'", "NULL")]
    [InlineData("'Admin'", Customer)]
    [InlineData("'Other'", Customer)]
    [InlineData("'Other'", "NULL")]
    public async Task User_role_rejects(string role, string customerId)
    {
        await using var session = await db.AsMigratorAsync();
        // Frees the customer, so the unique index cannot be what rejects the row.
        await session.ExecuteAsync("UPDATE users SET role = 'Admin', customer_id = NULL");

        var error = await session.FailsAsync(Rows.NewAdmin(("role", role), ("customer_id", customerId)));

        Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_users_role"), (error.SqlState, error.ConstraintName));
    }

    [Theory]
    [InlineData("normalized_user_name", "'OTHER'", "ck_users_normalized_names")]
    [InlineData("normalized_email", "'OTHER'", "ck_users_normalized_names")]
    [InlineData("access_failed_count", "-1", "ck_users_access_failed_count")]
    public async Task User_check_rejects(string column, string sql, string constraint)
    {
        await AssertRejectedAsync(Rows.NewAdmin((column, sql)), constraint);
    }

    [Fact]
    public async Task Email_and_customer_belong_to_one_user()
    {
        await using var session = await db.AsMigratorAsync();
        await session.ExecuteAsync(Rows.NewCustomer());

        var sameCustomer = await session.FailsAsync(
            Rows.NewAdmin(("role", "'Customer'"), ("customer_id", Customer)));
        Assert.Equal("uq_users_customer_id", sameCustomer.ConstraintName);
        var sameEmail = await session.FailsAsync(Rows.NewAdmin(
            ("normalized_user_name", "'ADA@EXAMPLE.TEST'"), ("normalized_email", "'ADA@EXAMPLE.TEST'")));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, sameEmail.SqlState);
        Assert.StartsWith("uq_users_normalized_", sameEmail.ConstraintName);
    }

    [Theory]
    [InlineData("purpose", "'Other'", "ck_verification_codes_purpose")]
    [InlineData("code_hash", "decode(repeat('00', 31), 'hex')", "ck_verification_codes_code_hash")]
    [InlineData("code_hash", "decode(repeat('00', 33), 'hex')", "ck_verification_codes_code_hash")]
    [InlineData("failed_attempts", "-1", "ck_verification_codes_failed_attempts")]
    [InlineData("failed_attempts", "6", "ck_verification_codes_failed_attempts")]
    public async Task Verification_code_check_rejects(string column, string sql, string constraint)
    {
        await AssertRejectedAsync(Rows.VerificationCode((column, sql)), constraint);
    }

    [Fact]
    public async Task Only_one_verification_code_per_purpose_is_active()
    {
        await using var session = await db.AsMigratorAsync();
        await session.ExecuteAsync(Rows.VerificationCode());
        await session.ExecuteAsync(Rows.VerificationCode(("purpose", "'PinSetup'")));
        await session.ExecuteAsync(Rows.VerificationCode(("consumed_at", Now)));
        await session.ExecuteAsync(Rows.VerificationCode(("invalidated_at", Now)));

        var second = await session.FailsAsync(Rows.VerificationCode());
        Assert.Equal("uq_verification_codes_active", second.ConstraintName);
        var bothEnds = await session.FailsAsync(
            Rows.VerificationCode(("consumed_at", Now), ("invalidated_at", Now)));
        Assert.Equal("ck_verification_codes_end", bothEnds.ConstraintName);
    }

    [Theory]
    [InlineData("NULL", "NULL", "NULL", "NULL", "0", true)]
    [InlineData("'h'", "'k'", Now, "NULL", "3", true)]
    [InlineData("'h'", "'k'", Now, Now, "5", true)]
    [InlineData("NULL", "'k'", Now, "NULL", "0", false)]
    [InlineData("'h'", "NULL", Now, "NULL", "0", false)]
    [InlineData("'h'", "'k'", "NULL", "NULL", "0", false)]
    [InlineData("NULL", "NULL", "NULL", Now, "0", false)]
    [InlineData("NULL", "NULL", "NULL", "NULL", "1", false)]
    public async Task Pin_is_either_complete_or_empty(
        string hash, string keyId, string changedAt, string lockedAt, string attempts, bool valid)
    {
        var insert = Rows.PinCredential(
            ("pin_hash", hash), ("pin_key_id", keyId), ("changed_at", changedAt), ("locked_at", lockedAt),
            ("failed_attempts", attempts));
        if (!valid)
        {
            await AssertRejectedAsync(insert, "ck_pin_credentials_state");
            return;
        }

        await using var session = await db.AsMigratorAsync();
        Assert.Equal(1, await session.ExecuteAsync(insert));
    }

    [Fact]
    public async Task Pin_attempts_cannot_be_negative()
    {
        await AssertRejectedAsync(
            Rows.PinCredential(
                ("pin_hash", "'h'"), ("pin_key_id", "'k'"), ("changed_at", Now), ("failed_attempts", "-1")),
            "ck_pin_credentials_failed_attempts");
    }

    [Theory]
    [InlineData("'User'", "NULL")]
    [InlineData("NULL", "gen_random_uuid()")]
    public async Task Audit_entity_needs_both_type_and_id(string type, string id)
    {
        await AssertRejectedAsync(Rows.AuditLog(("entity_type", type), ("entity_id", id)), "ck_audit_logs_entity");
    }

    private async Task AssertRejectedAsync(string sql, string constraint)
    {
        await using var session = await db.AsMigratorAsync();

        var error = await session.FailsAsync(sql);

        Assert.Equal((PostgresErrorCodes.CheckViolation, constraint), (error.SqlState, error.ConstraintName));
    }
}
