using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaySync.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class CustomersAccounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "customers",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_number = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                first_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                last_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                phone = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                transaction_limit = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_customers", x => x.id);
                table.CheckConstraint("ck_customers_customer_number", "customer_number COLLATE \"C\" ~ '^[1-9][0-9]{9}$'");
                table.CheckConstraint("ck_customers_first_name", "btrim(first_name) <> ''");
                table.CheckConstraint("ck_customers_last_name", "btrim(last_name) <> ''");
                table.CheckConstraint("ck_customers_phone", "phone IS NULL OR phone COLLATE \"C\" ~ '^[+][1-9][0-9]{7,14}$'");
                table.CheckConstraint("ck_customers_status", "status IN ('PendingApproval', 'Active', 'Rejected', 'Suspended')");
                table.CheckConstraint("ck_customers_transaction_limit", "transaction_limit IS NULL OR (transaction_limit > 0 AND transaction_limit <> 'NaN'::numeric)");
            });

        migrationBuilder.CreateTable(
            name: "accounts",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                account_number = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                currency = table.Column<string>(type: "character(3)", nullable: false),
                balance = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: true),
                status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                version = table.Column<long>(type: "bigint", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_accounts", x => x.id);
                table.CheckConstraint("ck_accounts_account_number", "account_number COLLATE \"C\" ~ '^[0-9]{12}$'");
                table.CheckConstraint("ck_accounts_closure", "(status = 'Closed' AND closed_at IS NOT NULL AND balance IS NOT NULL AND balance = 0) OR (status <> 'Closed' AND closed_at IS NULL)");
                table.CheckConstraint("ck_accounts_currency", "currency = 'TRY'");
                table.CheckConstraint("ck_accounts_kind", "kind IN ('Customer', 'System')");
                table.CheckConstraint("ck_accounts_kind_fields", "(kind = 'Customer' AND customer_id IS NOT NULL AND balance IS NOT NULL AND balance >= 0 AND balance <> 'NaN'::numeric AND version IS NOT NULL AND version >= 0) OR (kind = 'System' AND customer_id IS NULL AND balance IS NULL AND version IS NULL AND status = 'Active')");
                table.CheckConstraint("ck_accounts_status", "status IN ('Active', 'Passive', 'Closed')");
                table.ForeignKey(
                    name: "fk_accounts_customers_customer_id",
                    column: x => x.customer_id,
                    principalTable: "customers",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_accounts_customer_id_created_at_id",
            table: "accounts",
            columns: new[] { "customer_id", "created_at", "id" });

        migrationBuilder.CreateIndex(
            name: "uq_accounts_account_number",
            table: "accounts",
            column: "account_number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "uq_accounts_system_currency",
            table: "accounts",
            column: "currency",
            unique: true,
            filter: "kind = 'System'");

        migrationBuilder.CreateIndex(
            name: "uq_customers_customer_number",
            table: "customers",
            column: "customer_number",
            unique: true);

        // Counterparty of deposits and withdrawals. Its number starts with 0, customer numbers never do.
        migrationBuilder.Sql(
            """
            INSERT INTO accounts (id, account_number, kind, currency, status, created_at, updated_at)
            VALUES ('019acf00-0000-7000-8000-000000000001', '000000000001', 'System', 'TRY', 'Active',
                    '2026-11-30T00:00:00Z', '2026-11-30T00:00:00Z');
            """);

        migrationBuilder.Sql(
            """
            CREATE FUNCTION guard_closed_account() RETURNS trigger
            LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'closed accounts cannot be changed'
                    USING ERRCODE = 'check_violation', CONSTRAINT = 'guard_closed_account';
            END
            $$;

            REVOKE ALL ON FUNCTION guard_closed_account() FROM PUBLIC;

            CREATE TRIGGER guard_closed_account
                BEFORE UPDATE ON accounts
                FOR EACH ROW WHEN (OLD.status = 'Closed')
                EXECUTE FUNCTION guard_closed_account();
            """);

        // The roles are created by the environment setup (backend/db), not by migrations.
        migrationBuilder.Sql(
            """
            REVOKE ALL ON customers, accounts FROM PUBLIC;
            GRANT SELECT, INSERT, UPDATE (first_name, last_name, phone, status, transaction_limit, updated_at)
                ON customers TO paysync_app;
            GRANT SELECT, INSERT, UPDATE (balance, version, status, updated_at, closed_at)
                ON accounts TO paysync_app;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "accounts");

        migrationBuilder.DropTable(
            name: "customers");

        // Dropping the table removes the trigger but not its function.
        migrationBuilder.Sql("DROP FUNCTION guard_closed_account();");
    }
}
