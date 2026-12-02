CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;
CREATE TABLE customers (
    id uuid NOT NULL,
    customer_number character varying(10) NOT NULL,
    first_name character varying(100) NOT NULL,
    last_name character varying(100) NOT NULL,
    phone character varying(16),
    status character varying(20) NOT NULL,
    transaction_limit numeric(19,2),
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_customers PRIMARY KEY (id),
    CONSTRAINT ck_customers_customer_number CHECK (customer_number COLLATE "C" ~ '^[1-9][0-9]{9}$'),
    CONSTRAINT ck_customers_first_name CHECK (btrim(first_name) <> ''),
    CONSTRAINT ck_customers_last_name CHECK (btrim(last_name) <> ''),
    CONSTRAINT ck_customers_phone CHECK (phone IS NULL OR phone COLLATE "C" ~ '^[+][1-9][0-9]{7,14}$'),
    CONSTRAINT ck_customers_status CHECK (status IN ('PendingApproval', 'Active', 'Rejected', 'Suspended')),
    CONSTRAINT ck_customers_transaction_limit CHECK (transaction_limit IS NULL OR (transaction_limit > 0 AND transaction_limit <> 'NaN'::numeric))
);

CREATE TABLE accounts (
    id uuid NOT NULL,
    account_number character varying(12) NOT NULL,
    kind character varying(10) NOT NULL,
    customer_id uuid,
    currency character(3) NOT NULL,
    balance numeric(19,2),
    status character varying(10) NOT NULL,
    version bigint,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    closed_at timestamp with time zone,
    CONSTRAINT pk_accounts PRIMARY KEY (id),
    CONSTRAINT ck_accounts_account_number CHECK (account_number COLLATE "C" ~ '^[0-9]{12}$'),
    CONSTRAINT ck_accounts_closure CHECK ((status = 'Closed' AND closed_at IS NOT NULL AND balance IS NOT NULL AND balance = 0) OR (status <> 'Closed' AND closed_at IS NULL)),
    CONSTRAINT ck_accounts_currency CHECK (currency = 'TRY'),
    CONSTRAINT ck_accounts_kind CHECK (kind IN ('Customer', 'System')),
    CONSTRAINT ck_accounts_kind_fields CHECK ((kind = 'Customer' AND customer_id IS NOT NULL AND balance IS NOT NULL AND balance >= 0 AND balance <> 'NaN'::numeric AND version IS NOT NULL AND version >= 0) OR (kind = 'System' AND customer_id IS NULL AND balance IS NULL AND version IS NULL AND status = 'Active')),
    CONSTRAINT ck_accounts_status CHECK (status IN ('Active', 'Passive', 'Closed')),
    CONSTRAINT fk_accounts_customers_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) ON DELETE RESTRICT
);

CREATE INDEX ix_accounts_customer_id_created_at_id ON accounts (customer_id, created_at, id);

CREATE UNIQUE INDEX uq_accounts_account_number ON accounts (account_number);

CREATE UNIQUE INDEX uq_accounts_system_currency ON accounts (currency) WHERE kind = 'System';

CREATE UNIQUE INDEX uq_customers_customer_number ON customers (customer_number);

INSERT INTO accounts (id, account_number, kind, currency, status, created_at, updated_at)
VALUES ('019acf00-0000-7000-8000-000000000001', '000000000001', 'System', 'TRY', 'Active',
        '2026-11-30T00:00:00Z', '2026-11-30T00:00:00Z');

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

REVOKE ALL ON customers, accounts FROM PUBLIC;
GRANT SELECT, INSERT, UPDATE (first_name, last_name, phone, status, transaction_limit, updated_at)
    ON customers TO paysync_app;
GRANT SELECT, INSERT, UPDATE (balance, version, status, updated_at, closed_at)
    ON accounts TO paysync_app;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261130193233_CustomersAccounts', '10.0.15');

COMMIT;

START TRANSACTION;
CREATE TABLE users (
    id uuid NOT NULL,
    customer_id uuid,
    role character varying(10) NOT NULL,
    user_name character varying(256) NOT NULL,
    normalized_user_name character varying(256) NOT NULL,
    email character varying(256) NOT NULL,
    normalized_email character varying(256) NOT NULL,
    email_confirmed boolean NOT NULL,
    password_hash text NOT NULL,
    security_stamp text NOT NULL,
    concurrency_stamp text NOT NULL,
    phone_number text,
    phone_number_confirmed boolean NOT NULL,
    two_factor_enabled boolean NOT NULL,
    lockout_end timestamp with time zone,
    lockout_enabled boolean NOT NULL,
    access_failed_count integer NOT NULL,
    CONSTRAINT pk_users PRIMARY KEY (id),
    CONSTRAINT ck_users_access_failed_count CHECK (access_failed_count >= 0),
    CONSTRAINT ck_users_normalized_names CHECK (normalized_user_name = normalized_email),
    CONSTRAINT ck_users_role CHECK ((role = 'Customer' AND customer_id IS NOT NULL) OR (role = 'Admin' AND customer_id IS NULL)),
    CONSTRAINT fk_users_customers_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) ON DELETE RESTRICT
);

CREATE TABLE audit_logs (
    id uuid NOT NULL,
    occurred_at timestamp with time zone NOT NULL,
    actor_user_id uuid,
    action character varying(60) NOT NULL,
    entity_type character varying(30),
    entity_id uuid,
    details jsonb,
    trace_id character varying(64) NOT NULL,
    client_ip inet,
    CONSTRAINT pk_audit_logs PRIMARY KEY (id),
    CONSTRAINT ck_audit_logs_entity CHECK (num_nonnulls(entity_type, entity_id) IN (0, 2)),
    CONSTRAINT fk_audit_logs_users_actor_user_id FOREIGN KEY (actor_user_id) REFERENCES users (id) ON DELETE RESTRICT
);

CREATE TABLE pin_credentials (
    user_id uuid NOT NULL,
    pin_hash text,
    pin_key_id character varying(32),
    failed_attempts smallint NOT NULL DEFAULT 0,
    locked_at timestamp with time zone,
    changed_at timestamp with time zone,
    CONSTRAINT pk_pin_credentials PRIMARY KEY (user_id),
    CONSTRAINT ck_pin_credentials_failed_attempts CHECK (failed_attempts >= 0),
    CONSTRAINT ck_pin_credentials_state CHECK ((pin_hash IS NULL AND pin_key_id IS NULL AND changed_at IS NULL AND locked_at IS NULL AND failed_attempts = 0) OR (pin_hash IS NOT NULL AND pin_key_id IS NOT NULL AND changed_at IS NOT NULL)),
    CONSTRAINT fk_pin_credentials_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
);

CREATE TABLE sessions (
    id uuid NOT NULL,
    user_id uuid NOT NULL,
    created_at timestamp with time zone NOT NULL,
    expires_at timestamp with time zone NOT NULL,
    revoked_at timestamp with time zone,
    revocation_reason character varying(30),
    CONSTRAINT pk_sessions PRIMARY KEY (id),
    CONSTRAINT ck_sessions_expires_at CHECK (expires_at > created_at),
    CONSTRAINT ck_sessions_revocation CHECK ((revoked_at IS NULL AND revocation_reason IS NULL) OR (revoked_at IS NOT NULL AND revocation_reason IS NOT NULL AND revocation_reason = 'Logout')),
    CONSTRAINT fk_sessions_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
);

CREATE TABLE user_claims (
    id integer GENERATED BY DEFAULT AS IDENTITY,
    user_id uuid NOT NULL,
    claim_type text,
    claim_value text,
    CONSTRAINT pk_user_claims PRIMARY KEY (id),
    CONSTRAINT fk_user_claims_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
);

CREATE TABLE user_logins (
    login_provider text NOT NULL,
    provider_key text NOT NULL,
    provider_display_name text,
    user_id uuid NOT NULL,
    CONSTRAINT pk_user_logins PRIMARY KEY (login_provider, provider_key),
    CONSTRAINT fk_user_logins_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
);

CREATE TABLE user_tokens (
    user_id uuid NOT NULL,
    login_provider text NOT NULL,
    name text NOT NULL,
    value text,
    CONSTRAINT pk_user_tokens PRIMARY KEY (user_id, login_provider, name),
    CONSTRAINT fk_user_tokens_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
);

CREATE TABLE verification_codes (
    id uuid NOT NULL,
    user_id uuid NOT NULL,
    purpose character varying(20) NOT NULL,
    code_hash bytea NOT NULL,
    code_key_id character varying(32) NOT NULL,
    failed_attempts smallint NOT NULL DEFAULT 0,
    created_at timestamp with time zone NOT NULL,
    expires_at timestamp with time zone NOT NULL,
    consumed_at timestamp with time zone,
    invalidated_at timestamp with time zone,
    CONSTRAINT pk_verification_codes PRIMARY KEY (id),
    CONSTRAINT ck_verification_codes_code_hash CHECK (octet_length(code_hash) = 32),
    CONSTRAINT ck_verification_codes_end CHECK (consumed_at IS NULL OR invalidated_at IS NULL),
    CONSTRAINT ck_verification_codes_expires_at CHECK (expires_at > created_at),
    CONSTRAINT ck_verification_codes_failed_attempts CHECK (failed_attempts BETWEEN 0 AND 5),
    CONSTRAINT ck_verification_codes_purpose CHECK (purpose IN ('EmailVerification', 'PinSetup')),
    CONSTRAINT fk_verification_codes_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
);

CREATE INDEX ix_customers_status_created_at_id ON customers (status, created_at, id);

CREATE INDEX ix_user_claims_user_id ON user_claims (user_id);

CREATE INDEX ix_user_logins_user_id ON user_logins (user_id);

CREATE UNIQUE INDEX uq_users_customer_id ON users (customer_id);

CREATE UNIQUE INDEX uq_users_normalized_email ON users (normalized_email);

CREATE UNIQUE INDEX uq_users_normalized_user_name ON users (normalized_user_name);

CREATE INDEX ix_verification_codes_user_id_purpose_created_at ON verification_codes (user_id, purpose, created_at);

CREATE UNIQUE INDEX uq_verification_codes_active ON verification_codes (user_id, purpose) WHERE consumed_at IS NULL AND invalidated_at IS NULL;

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

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261130225621_IdentitySessionsPinAudit', '10.0.15');

COMMIT;

START TRANSACTION;
CREATE TABLE payment_authorizations (
    id uuid NOT NULL,
    user_id uuid NOT NULL,
    type character varying(10) NOT NULL,
    source_account_id uuid NOT NULL,
    destination_account_id uuid,
    recipient_masked_name character varying(210),
    amount numeric(19,2) NOT NULL,
    currency character(3) NOT NULL,
    description character varying(140),
    details_hash bytea NOT NULL,
    hash_version smallint NOT NULL,
    created_at timestamp with time zone NOT NULL,
    expires_at timestamp with time zone NOT NULL,
    consumed_at timestamp with time zone,
    CONSTRAINT pk_payment_authorizations PRIMARY KEY (id),
    CONSTRAINT ck_payment_authorizations_amount CHECK (amount > 0 AND amount <> 'NaN'::numeric),
    CONSTRAINT ck_payment_authorizations_consumed_at CHECK (consumed_at IS NULL OR consumed_at < expires_at),
    CONSTRAINT ck_payment_authorizations_currency CHECK (currency = 'TRY'),
    CONSTRAINT ck_payment_authorizations_details_hash CHECK (octet_length(details_hash) = 32),
    CONSTRAINT ck_payment_authorizations_expires_at CHECK (expires_at > created_at),
    CONSTRAINT ck_payment_authorizations_hash_version CHECK (hash_version = 1),
    CONSTRAINT ck_payment_authorizations_type CHECK (type IN ('Withdrawal', 'Transfer')),
    CONSTRAINT ck_payment_authorizations_type_fields CHECK ((type = 'Withdrawal' AND destination_account_id IS NULL AND recipient_masked_name IS NULL) OR (type = 'Transfer' AND destination_account_id IS NOT NULL AND destination_account_id <> source_account_id AND recipient_masked_name IS NOT NULL)),
    CONSTRAINT fk_payment_authorizations_accounts_destination_account_id FOREIGN KEY (destination_account_id) REFERENCES accounts (id) ON DELETE RESTRICT,
    CONSTRAINT fk_payment_authorizations_accounts_source_account_id FOREIGN KEY (source_account_id) REFERENCES accounts (id) ON DELETE RESTRICT,
    CONSTRAINT fk_payment_authorizations_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
);

CREATE TABLE transactions (
    id uuid NOT NULL,
    reference_number character varying(25) NOT NULL,
    type character varying(10) NOT NULL,
    status character varying(10) NOT NULL,
    initiated_by_user_id uuid NOT NULL,
    authorization_id uuid,
    idempotency_key character varying(64),
    request_hash bytea NOT NULL,
    hash_version smallint NOT NULL,
    source_account_id uuid,
    destination_account_id uuid,
    amount numeric(19,2) NOT NULL,
    currency character(3) NOT NULL,
    description character varying(140),
    error_code character varying(50),
    created_at timestamp with time zone NOT NULL,
    completed_at timestamp with time zone,
    CONSTRAINT pk_transactions PRIMARY KEY (id),
    CONSTRAINT ck_transactions_amount CHECK (amount > 0 AND amount <> 'NaN'::numeric),
    CONSTRAINT ck_transactions_currency CHECK (currency = 'TRY'),
    CONSTRAINT ck_transactions_hash_version CHECK (hash_version = 1),
    CONSTRAINT ck_transactions_reference_number CHECK (reference_number COLLATE "C" ~ '^TRX-[0-9]{8}-[0-9A-HJKMNP-TV-Z]{12}$'),
    CONSTRAINT ck_transactions_request_hash CHECK (octet_length(request_hash) = 32),
    CONSTRAINT ck_transactions_status CHECK (status IN ('Pending', 'Succeeded', 'Failed')),
    CONSTRAINT ck_transactions_status_fields CHECK ((status = 'Pending' AND completed_at IS NULL AND error_code IS NULL) OR (status = 'Succeeded' AND completed_at IS NOT NULL AND error_code IS NULL) OR (status = 'Failed' AND completed_at IS NOT NULL AND error_code IS NOT NULL)),
    CONSTRAINT ck_transactions_type CHECK (type IN ('Deposit', 'Withdrawal', 'Transfer')),
    CONSTRAINT ck_transactions_type_accounts CHECK ((type = 'Deposit' AND source_account_id IS NULL AND destination_account_id IS NOT NULL) OR (type = 'Withdrawal' AND source_account_id IS NOT NULL AND destination_account_id IS NULL) OR (type = 'Transfer' AND source_account_id IS NOT NULL AND destination_account_id IS NOT NULL AND source_account_id <> destination_account_id)),
    CONSTRAINT ck_transactions_type_request CHECK ((type = 'Deposit' AND authorization_id IS NULL AND idempotency_key IS NOT NULL AND idempotency_key COLLATE "C" ~ '^[!-~]{1,64}$') OR (type IN ('Withdrawal', 'Transfer') AND authorization_id IS NOT NULL AND idempotency_key IS NULL)),
    CONSTRAINT fk_transactions_accounts_destination_account_id FOREIGN KEY (destination_account_id) REFERENCES accounts (id) ON DELETE RESTRICT,
    CONSTRAINT fk_transactions_accounts_source_account_id FOREIGN KEY (source_account_id) REFERENCES accounts (id) ON DELETE RESTRICT,
    CONSTRAINT fk_transactions_payment_authorizations_authorization_id FOREIGN KEY (authorization_id) REFERENCES payment_authorizations (id) ON DELETE RESTRICT,
    CONSTRAINT fk_transactions_users_initiated_by_user_id FOREIGN KEY (initiated_by_user_id) REFERENCES users (id) ON DELETE RESTRICT
);

CREATE TABLE ledger_entries (
    id uuid NOT NULL,
    transaction_id uuid NOT NULL,
    account_id uuid NOT NULL,
    direction character varying(6) NOT NULL,
    amount numeric(19,2) NOT NULL,
    balance_after numeric(19,2),
    account_version bigint,
    posted_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_ledger_entries PRIMARY KEY (id),
    CONSTRAINT ck_ledger_entries_account_version CHECK (account_version IS NULL OR account_version > 0),
    CONSTRAINT ck_ledger_entries_amount CHECK (amount > 0 AND amount <> 'NaN'::numeric),
    CONSTRAINT ck_ledger_entries_balance_after CHECK (balance_after IS NULL OR (balance_after >= 0 AND balance_after <> 'NaN'::numeric)),
    CONSTRAINT ck_ledger_entries_customer_fields CHECK (num_nonnulls(balance_after, account_version) IN (0, 2)),
    CONSTRAINT ck_ledger_entries_direction CHECK (direction IN ('Debit', 'Credit')),
    CONSTRAINT fk_ledger_entries_accounts_account_id FOREIGN KEY (account_id) REFERENCES accounts (id) ON DELETE RESTRICT,
    CONSTRAINT fk_ledger_entries_transactions_transaction_id FOREIGN KEY (transaction_id) REFERENCES transactions (id) ON DELETE RESTRICT
);

CREATE UNIQUE INDEX uq_ledger_entries_account_id_account_version ON ledger_entries (account_id, account_version);

CREATE UNIQUE INDEX uq_ledger_entries_transaction_id_direction ON ledger_entries (transaction_id, direction);

CREATE INDEX ix_transactions_pending_created_at_id ON transactions (created_at, id) WHERE status = 'Pending';

CREATE UNIQUE INDEX uq_transactions_authorization_id ON transactions (authorization_id);

CREATE UNIQUE INDEX uq_transactions_initiated_by_user_id_idempotency_key ON transactions (initiated_by_user_id, idempotency_key);

CREATE UNIQUE INDEX uq_transactions_reference_number ON transactions (reference_number);

ALTER FUNCTION public.guard_closed_account() SET search_path = pg_catalog, pg_temp;

CREATE FUNCTION reject_removal() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    RAISE EXCEPTION 'rows of % cannot be removed', TG_TABLE_NAME
        USING ERRCODE = 'check_violation', CONSTRAINT = 'reject_removal';
END
$$;

-- OLD kopyasına yalnızca değişebilen kolonlar aktarılır; sonradan eklenenler dahil gerisi karşılaştırılır.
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

-- COMMIT'te son hali okur. Kilit gerekmez: defter satırları yalnızca Succeeded geçişiyle
-- birlikte kabul edilir, sonradan ekleneni unique indeks reddeder.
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

REVOKE ALL ON payment_authorizations, transactions, ledger_entries FROM PUBLIC;
GRANT SELECT, INSERT, UPDATE (consumed_at) ON payment_authorizations TO paysync_app;
GRANT SELECT, INSERT, UPDATE (status, error_code, completed_at) ON transactions TO paysync_app;
GRANT SELECT, INSERT ON ledger_entries TO paysync_app;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261201115758_PaymentsLedger', '10.0.15');

COMMIT;

START TRANSACTION;
CREATE INDEX ix_transactions_created_at ON transactions (created_at);

CREATE INDEX ix_transactions_destination_account_id_created_at_id ON transactions (destination_account_id, created_at, id);

CREATE INDEX ix_transactions_source_account_id_created_at_id ON transactions (source_account_id, created_at, id);

CREATE INDEX ix_ledger_entries_account_id_posted_at ON ledger_entries (account_id, posted_at);

CREATE INDEX ix_ledger_entries_posted_at ON ledger_entries (posted_at);

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261201163324_HistoryReportIndexes', '10.0.15');

COMMIT;

