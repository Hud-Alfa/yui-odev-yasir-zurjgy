using System.Net;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PaySync.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class IdentitySessionsPinAudit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "users",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                role = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                user_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                normalized_user_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                normalized_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                email_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                password_hash = table.Column<string>(type: "text", nullable: false),
                security_stamp = table.Column<string>(type: "text", nullable: false),
                concurrency_stamp = table.Column<string>(type: "text", nullable: false),
                phone_number = table.Column<string>(type: "text", nullable: true),
                phone_number_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                two_factor_enabled = table.Column<bool>(type: "boolean", nullable: false),
                lockout_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                lockout_enabled = table.Column<bool>(type: "boolean", nullable: false),
                access_failed_count = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_users", x => x.id);
                table.CheckConstraint("ck_users_access_failed_count", "access_failed_count >= 0");
                table.CheckConstraint("ck_users_normalized_names", "normalized_user_name = normalized_email");
                table.CheckConstraint("ck_users_role", "(role = 'Customer' AND customer_id IS NOT NULL) OR (role = 'Admin' AND customer_id IS NULL)");
                table.ForeignKey(
                    name: "fk_users_customers_customer_id",
                    column: x => x.customer_id,
                    principalTable: "customers",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "audit_logs",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                action = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                entity_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                entity_id = table.Column<Guid>(type: "uuid", nullable: true),
                details = table.Column<string>(type: "jsonb", nullable: true),
                trace_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                client_ip = table.Column<IPAddress>(type: "inet", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_audit_logs", x => x.id);
                table.CheckConstraint("ck_audit_logs_entity", "num_nonnulls(entity_type, entity_id) IN (0, 2)");
                table.ForeignKey(
                    name: "fk_audit_logs_users_actor_user_id",
                    column: x => x.actor_user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "pin_credentials",
            columns: table => new
            {
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                pin_hash = table.Column<string>(type: "text", nullable: true),
                pin_key_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                failed_attempts = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)0),
                locked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_pin_credentials", x => x.user_id);
                table.CheckConstraint("ck_pin_credentials_failed_attempts", "failed_attempts >= 0");
                table.CheckConstraint("ck_pin_credentials_state", "(pin_hash IS NULL AND pin_key_id IS NULL AND changed_at IS NULL AND locked_at IS NULL AND failed_attempts = 0) OR (pin_hash IS NOT NULL AND pin_key_id IS NOT NULL AND changed_at IS NOT NULL)");
                table.ForeignKey(
                    name: "fk_pin_credentials_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "sessions",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                revocation_reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sessions", x => x.id);
                table.CheckConstraint("ck_sessions_expires_at", "expires_at > created_at");
                table.CheckConstraint("ck_sessions_revocation", "(revoked_at IS NULL AND revocation_reason IS NULL) OR (revoked_at IS NOT NULL AND revocation_reason IS NOT NULL AND revocation_reason = 'Logout')");
                table.ForeignKey(
                    name: "fk_sessions_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "user_claims",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                claim_type = table.Column<string>(type: "text", nullable: true),
                claim_value = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_user_claims", x => x.id);
                table.ForeignKey(
                    name: "fk_user_claims_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "user_logins",
            columns: table => new
            {
                login_provider = table.Column<string>(type: "text", nullable: false),
                provider_key = table.Column<string>(type: "text", nullable: false),
                provider_display_name = table.Column<string>(type: "text", nullable: true),
                user_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_user_logins", x => new { x.login_provider, x.provider_key });
                table.ForeignKey(
                    name: "fk_user_logins_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "user_tokens",
            columns: table => new
            {
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                login_provider = table.Column<string>(type: "text", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
                value = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_user_tokens", x => new { x.user_id, x.login_provider, x.name });
                table.ForeignKey(
                    name: "fk_user_tokens_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "verification_codes",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                purpose = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                code_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                code_key_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                failed_attempts = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)0),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                invalidated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_verification_codes", x => x.id);
                table.CheckConstraint("ck_verification_codes_code_hash", "octet_length(code_hash) = 32");
                table.CheckConstraint("ck_verification_codes_end", "consumed_at IS NULL OR invalidated_at IS NULL");
                table.CheckConstraint("ck_verification_codes_expires_at", "expires_at > created_at");
                table.CheckConstraint("ck_verification_codes_failed_attempts", "failed_attempts BETWEEN 0 AND 5");
                table.CheckConstraint("ck_verification_codes_purpose", "purpose IN ('EmailVerification', 'PinSetup')");
                table.ForeignKey(
                    name: "fk_verification_codes_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_customers_status_created_at_id",
            table: "customers",
            columns: new[] { "status", "created_at", "id" });

        migrationBuilder.CreateIndex(
            name: "ix_user_claims_user_id",
            table: "user_claims",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_user_logins_user_id",
            table: "user_logins",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "uq_users_customer_id",
            table: "users",
            column: "customer_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "uq_users_normalized_email",
            table: "users",
            column: "normalized_email",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "uq_users_normalized_user_name",
            table: "users",
            column: "normalized_user_name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_verification_codes_user_id_purpose_created_at",
            table: "verification_codes",
            columns: new[] { "user_id", "purpose", "created_at" });

        migrationBuilder.CreateIndex(
            name: "uq_verification_codes_active",
            table: "verification_codes",
            columns: new[] { "user_id", "purpose" },
            unique: true,
            filter: "consumed_at IS NULL AND invalidated_at IS NULL");

        // Shared by every append-only table. A statement trigger also covers TRUNCATE. The fixed
        // search_path keeps the caller from choosing what the names in the function mean.
        migrationBuilder.Sql(
            """
            CREATE FUNCTION reject_mutation() RETURNS trigger
            LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
            BEGIN
                RAISE EXCEPTION '% is append-only', TG_TABLE_NAME
                    USING ERRCODE = 'check_violation', CONSTRAINT = 'reject_mutation';
            END
            $$;

            REVOKE ALL ON FUNCTION reject_mutation() FROM PUBLIC;

            CREATE TRIGGER reject_mutation
                BEFORE UPDATE OR DELETE OR TRUNCATE ON audit_logs
                FOR EACH STATEMENT
                EXECUTE FUNCTION reject_mutation();
            """);

        migrationBuilder.Sql(
            """
            REVOKE ALL ON users, user_claims, user_logins, user_tokens,
                sessions, verification_codes, pin_credentials, audit_logs FROM PUBLIC;
            GRANT SELECT, INSERT, UPDATE (password_hash, security_stamp, concurrency_stamp, lockout_end,
                    lockout_enabled, access_failed_count, email_confirmed, phone_number_confirmed,
                    two_factor_enabled, phone_number)
                ON users TO paysync_app;
            GRANT SELECT ON user_claims, user_logins, user_tokens TO paysync_app;
            GRANT SELECT, INSERT, UPDATE (revoked_at, revocation_reason) ON sessions TO paysync_app;
            GRANT SELECT, INSERT, UPDATE (failed_attempts, consumed_at, invalidated_at)
                ON verification_codes TO paysync_app;
            GRANT SELECT, INSERT, UPDATE (pin_hash, pin_key_id, failed_attempts, locked_at, changed_at)
                ON pin_credentials TO paysync_app;
            GRANT SELECT, INSERT ON audit_logs TO paysync_app;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "audit_logs");

        migrationBuilder.DropTable(
            name: "pin_credentials");

        migrationBuilder.DropTable(
            name: "sessions");

        migrationBuilder.DropTable(
            name: "user_claims");

        migrationBuilder.DropTable(
            name: "user_logins");

        migrationBuilder.DropTable(
            name: "user_tokens");

        migrationBuilder.DropTable(
            name: "verification_codes");

        migrationBuilder.DropTable(
            name: "users");

        migrationBuilder.DropIndex(
            name: "ix_customers_status_created_at_id",
            table: "customers");

        // Dropping the table removes the trigger but not its function.
        migrationBuilder.Sql("DROP FUNCTION reject_mutation();");
    }
}
