using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaySync.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class PaymentsLedger : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "payment_authorizations",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                source_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                destination_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                recipient_masked_name = table.Column<string>(type: "character varying(210)", maxLength: 210, nullable: true),
                amount = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character(3)", nullable: false),
                description = table.Column<string>(type: "character varying(140)", maxLength: 140, nullable: true),
                details_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                hash_version = table.Column<short>(type: "smallint", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payment_authorizations", x => x.id);
                table.CheckConstraint("ck_payment_authorizations_amount", "amount > 0 AND amount <> 'NaN'::numeric");
                table.CheckConstraint("ck_payment_authorizations_consumed_at", "consumed_at IS NULL OR consumed_at < expires_at");
                table.CheckConstraint("ck_payment_authorizations_currency", "currency = 'TRY'");
                table.CheckConstraint("ck_payment_authorizations_details_hash", "octet_length(details_hash) = 32");
                table.CheckConstraint("ck_payment_authorizations_expires_at", "expires_at > created_at");
                table.CheckConstraint("ck_payment_authorizations_hash_version", "hash_version = 1");
                table.CheckConstraint("ck_payment_authorizations_type", "type IN ('Withdrawal', 'Transfer')");
                table.CheckConstraint("ck_payment_authorizations_type_fields", "(type = 'Withdrawal' AND destination_account_id IS NULL AND recipient_masked_name IS NULL) OR (type = 'Transfer' AND destination_account_id IS NOT NULL AND destination_account_id <> source_account_id AND recipient_masked_name IS NOT NULL)");
                table.ForeignKey(
                    name: "fk_payment_authorizations_accounts_destination_account_id",
                    column: x => x.destination_account_id,
                    principalTable: "accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_payment_authorizations_accounts_source_account_id",
                    column: x => x.source_account_id,
                    principalTable: "accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_payment_authorizations_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "transactions",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                reference_number = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                initiated_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                authorization_id = table.Column<Guid>(type: "uuid", nullable: true),
                idempotency_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                request_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                hash_version = table.Column<short>(type: "smallint", nullable: false),
                source_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                destination_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                amount = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character(3)", nullable: false),
                description = table.Column<string>(type: "character varying(140)", maxLength: 140, nullable: true),
                error_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_transactions", x => x.id);
                table.CheckConstraint("ck_transactions_amount", "amount > 0 AND amount <> 'NaN'::numeric");
                table.CheckConstraint("ck_transactions_currency", "currency = 'TRY'");
                table.CheckConstraint("ck_transactions_hash_version", "hash_version = 1");
                table.CheckConstraint("ck_transactions_reference_number", "reference_number COLLATE \"C\" ~ '^TRX-[0-9]{8}-[0-9A-HJKMNP-TV-Z]{12}$'");
                table.CheckConstraint("ck_transactions_request_hash", "octet_length(request_hash) = 32");
                table.CheckConstraint("ck_transactions_status", "status IN ('Pending', 'Succeeded', 'Failed')");
                table.CheckConstraint("ck_transactions_status_fields", "(status = 'Pending' AND completed_at IS NULL AND error_code IS NULL) OR (status = 'Succeeded' AND completed_at IS NOT NULL AND error_code IS NULL) OR (status = 'Failed' AND completed_at IS NOT NULL AND error_code IS NOT NULL)");
                table.CheckConstraint("ck_transactions_type", "type IN ('Deposit', 'Withdrawal', 'Transfer')");
                table.CheckConstraint("ck_transactions_type_accounts", "(type = 'Deposit' AND source_account_id IS NULL AND destination_account_id IS NOT NULL) OR (type = 'Withdrawal' AND source_account_id IS NOT NULL AND destination_account_id IS NULL) OR (type = 'Transfer' AND source_account_id IS NOT NULL AND destination_account_id IS NOT NULL AND source_account_id <> destination_account_id)");
                table.CheckConstraint("ck_transactions_type_request", "(type = 'Deposit' AND authorization_id IS NULL AND idempotency_key IS NOT NULL AND idempotency_key COLLATE \"C\" ~ '^[!-~]{1,64}$') OR (type IN ('Withdrawal', 'Transfer') AND authorization_id IS NOT NULL AND idempotency_key IS NULL)");
                table.ForeignKey(
                    name: "fk_transactions_accounts_destination_account_id",
                    column: x => x.destination_account_id,
                    principalTable: "accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_transactions_accounts_source_account_id",
                    column: x => x.source_account_id,
                    principalTable: "accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_transactions_payment_authorizations_authorization_id",
                    column: x => x.authorization_id,
                    principalTable: "payment_authorizations",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_transactions_users_initiated_by_user_id",
                    column: x => x.initiated_by_user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ledger_entries",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                direction = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false),
                amount = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                balance_after = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: true),
                account_version = table.Column<long>(type: "bigint", nullable: true),
                posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_ledger_entries", x => x.id);
                table.CheckConstraint("ck_ledger_entries_account_version", "account_version IS NULL OR account_version > 0");
                table.CheckConstraint("ck_ledger_entries_amount", "amount > 0 AND amount <> 'NaN'::numeric");
                table.CheckConstraint("ck_ledger_entries_balance_after", "balance_after IS NULL OR (balance_after >= 0 AND balance_after <> 'NaN'::numeric)");
                table.CheckConstraint("ck_ledger_entries_customer_fields", "num_nonnulls(balance_after, account_version) IN (0, 2)");
                table.CheckConstraint("ck_ledger_entries_direction", "direction IN ('Debit', 'Credit')");
                table.ForeignKey(
                    name: "fk_ledger_entries_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_ledger_entries_transactions_transaction_id",
                    column: x => x.transaction_id,
                    principalTable: "transactions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "uq_ledger_entries_account_id_account_version",
            table: "ledger_entries",
            columns: new[] { "account_id", "account_version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "uq_ledger_entries_transaction_id_direction",
            table: "ledger_entries",
            columns: new[] { "transaction_id", "direction" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_transactions_pending_created_at_id",
            table: "transactions",
            columns: new[] { "created_at", "id" },
            filter: "status = 'Pending'");

        migrationBuilder.CreateIndex(
            name: "uq_transactions_authorization_id",
            table: "transactions",
            column: "authorization_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "uq_transactions_initiated_by_user_id_idempotency_key",
            table: "transactions",
            columns: new[] { "initiated_by_user_id", "idempotency_key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "uq_transactions_reference_number",
            table: "transactions",
            column: "reference_number",
            unique: true);

        migrationBuilder.Sql(
            """
            ALTER FUNCTION public.guard_closed_account() SET search_path = pg_catalog, pg_temp;

            CREATE FUNCTION reject_removal() RETURNS trigger
            LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
            BEGIN
                RAISE EXCEPTION 'rows of % cannot be removed', TG_TABLE_NAME
                    USING ERRCODE = 'check_violation', CONSTRAINT = 'reject_removal';
            END
            $$;

            -- The copy of OLD takes over the columns that may change, so every other column is
            -- compared, including any that is added later.
            CREATE FUNCTION guard_payment_authorization() RETURNS trigger
            LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
            DECLARE
                allowed public.payment_authorizations := OLD;
            BEGIN
                allowed.consumed_at := NEW.consumed_at;
                IF OLD.consumed_at IS NULL AND NEW.consumed_at IS NOT NULL
                    AND NEW IS NOT DISTINCT FROM allowed THEN
                    RETURN NEW;
                END IF;

                RAISE EXCEPTION 'an authorization can only be consumed, and only once'
                    USING ERRCODE = 'check_violation', CONSTRAINT = 'guard_payment_authorization';
            END
            $$;

            CREATE FUNCTION guard_transaction() RETURNS trigger
            LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
            DECLARE
                allowed public.transactions;
            BEGIN
                -- Only listed cases pass, so a NULL status cannot skip the check.
                IF TG_OP = 'INSERT' THEN
                    IF NEW.status = 'Pending' THEN
                        RETURN NEW;
                    END IF;
                ELSE
                    allowed := OLD;
                    allowed.status := NEW.status;
                    allowed.error_code := NEW.error_code;
                    allowed.completed_at := NEW.completed_at;
                    IF OLD.status = 'Pending' AND NEW.status IN ('Succeeded', 'Failed')
                        AND NEW IS NOT DISTINCT FROM allowed THEN
                        RETURN NEW;
                    END IF;
                END IF;

                RAISE EXCEPTION 'a transaction starts as Pending and can only be completed, and only once'
                    USING ERRCODE = 'check_violation', CONSTRAINT = 'guard_transaction';
            END
            $$;

            -- Runs at commit and reads the final rows. It needs no lock: entries pass only together
            -- with the change to Succeeded, and the unique index leaves no room for later ones.
            CREATE FUNCTION check_transaction_posting() RETURNS trigger
            LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
            DECLARE
                checked public.transactions;
                expected integer;
                entries integer;
                valid_directions integer;
            BEGIN
                IF TG_TABLE_NAME = 'transactions' THEN
                    SELECT * INTO STRICT checked FROM public.transactions WHERE id = NEW.id;
                ELSE
                    SELECT * INTO STRICT checked FROM public.transactions WHERE id = NEW.transaction_id;
                END IF;

                -- The debit belongs to the source and the credit to the destination. The side
                -- that the type leaves empty belongs to the system account. FILTER skips NULL,
                -- so an unknown result counts as invalid.
                SELECT count(*),
                    count(DISTINCT e.direction) FILTER (WHERE
                        e.amount = checked.amount
                        AND a.currency = checked.currency
                        AND ((a.kind = 'Customer' AND e.account_version IS NOT NULL AND e.account_id = side.account_id)
                            OR (a.kind = 'System' AND e.account_version IS NULL AND side.account_id IS NULL)))
                INTO entries, valid_directions
                FROM public.ledger_entries e
                JOIN public.accounts a ON a.id = e.account_id
                CROSS JOIN LATERAL (
                    SELECT CASE e.direction
                        WHEN 'Debit' THEN checked.source_account_id
                        ELSE checked.destination_account_id
                    END AS account_id) side
                WHERE e.transaction_id = checked.id;

                expected := CASE checked.status WHEN 'Succeeded' THEN 2 ELSE 0 END;
                IF entries IS DISTINCT FROM expected OR valid_directions IS DISTINCT FROM expected THEN
                    RAISE EXCEPTION 'the ledger entries do not match transaction % (%)', checked.id, checked.status
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'check_transaction_posting';
                END IF;

                RETURN NULL;
            END
            $$;

            REVOKE ALL ON FUNCTION reject_removal(), guard_payment_authorization(), guard_transaction(),
                check_transaction_posting() FROM PUBLIC;

            CREATE TRIGGER reject_mutation
                BEFORE UPDATE OR DELETE OR TRUNCATE ON ledger_entries
                FOR EACH STATEMENT
                EXECUTE FUNCTION reject_mutation();

            CREATE TRIGGER reject_removal
                BEFORE DELETE OR TRUNCATE ON payment_authorizations
                FOR EACH STATEMENT
                EXECUTE FUNCTION reject_removal();

            CREATE TRIGGER reject_removal
                BEFORE DELETE OR TRUNCATE ON transactions
                FOR EACH STATEMENT
                EXECUTE FUNCTION reject_removal();

            CREATE TRIGGER guard_payment_authorization
                BEFORE UPDATE ON payment_authorizations
                FOR EACH ROW
                EXECUTE FUNCTION guard_payment_authorization();

            CREATE TRIGGER guard_transaction
                BEFORE INSERT OR UPDATE ON transactions
                FOR EACH ROW
                EXECUTE FUNCTION guard_transaction();

            CREATE CONSTRAINT TRIGGER check_transaction_posting
                AFTER INSERT OR UPDATE ON transactions
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW
                EXECUTE FUNCTION check_transaction_posting();

            CREATE CONSTRAINT TRIGGER check_transaction_posting
                AFTER INSERT ON ledger_entries
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW
                EXECUTE FUNCTION check_transaction_posting();
            """);

        migrationBuilder.Sql(
            """
            REVOKE ALL ON payment_authorizations, transactions, ledger_entries FROM PUBLIC;
            GRANT SELECT, INSERT, UPDATE (consumed_at) ON payment_authorizations TO paysync_app;
            GRANT SELECT, INSERT, UPDATE (status, error_code, completed_at) ON transactions TO paysync_app;
            GRANT SELECT, INSERT ON ledger_entries TO paysync_app;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ledger_entries");

        migrationBuilder.DropTable(
            name: "transactions");

        migrationBuilder.DropTable(
            name: "payment_authorizations");

        // Dropping the tables removes the triggers but not their functions.
        migrationBuilder.Sql(
            """
            DROP FUNCTION check_transaction_posting(), guard_transaction(), guard_payment_authorization(),
                reject_removal();
            ALTER FUNCTION public.guard_closed_account() RESET search_path;
            """);
    }
}
