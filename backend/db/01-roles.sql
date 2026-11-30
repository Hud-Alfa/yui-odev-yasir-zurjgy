-- Cluster-wide setup, run once by psql as the superuser. Passwords are read from the
-- environment: "psql -v" would expose them in the process list.
\set ON_ERROR_STOP on
-- Terse errors do not echo the failing line, which may contain a password.
\set VERBOSITY terse
\getenv migrator_password PAYSYNC_MIGRATOR_PASSWORD
\getenv app_password PAYSYNC_APP_PASSWORD

-- CREATE ROLE carries the password in plain text, so keep it out of every server log path.
SET log_statement = 'none';
SET log_min_error_statement = 'panic';
SET log_min_duration_statement = -1;
SET log_min_duration_sample = -1;
SET log_transaction_sample_rate = 0;
SET password_encryption = 'scram-sha-256';

CREATE ROLE paysync_migrator LOGIN
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
    PASSWORD :'migrator_password';
CREATE ROLE paysync_app LOGIN
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
    PASSWORD :'app_password';

-- PUBLIC can also connect to the maintenance databases by default.
REVOKE ALL ON DATABASE postgres, template1 FROM PUBLIC;
