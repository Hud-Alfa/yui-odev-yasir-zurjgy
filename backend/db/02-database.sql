-- Privileges for one PaySync database, run by a superuser while connected to it.
-- Plain SQL only: the integration tests run this file on every database they create.
DO $$
BEGIN
    EXECUTE format('REVOKE ALL ON DATABASE %I FROM PUBLIC', current_database());
    EXECUTE format('GRANT CONNECT ON DATABASE %I TO paysync_migrator, paysync_app', current_database());
END
$$;

REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE, CREATE ON SCHEMA public TO paysync_migrator;
GRANT USAGE ON SCHEMA public TO paysync_app;
