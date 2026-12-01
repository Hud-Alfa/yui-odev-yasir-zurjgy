-- Küme genelinde kurulum; superuser olarak psql ile bir kez çalışır. Parolalar ortamdan okunur,
-- çünkü "psql -v" bunları süreç listesinde gösterir.
\set ON_ERROR_STOP on
-- Kısa hata mesajı, parola içerebilecek hatalı satırı yansıtmaz.
\set VERBOSITY terse
\getenv migrator_password PAYSYNC_MIGRATOR_PASSWORD
\getenv app_password PAYSYNC_APP_PASSWORD

-- CREATE ROLE parolayı düz metin taşır; hiçbir sunucu log yoluna girmemeli.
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

-- PUBLIC varsayılan olarak bakım veritabanlarına da bağlanabilir.
REVOKE ALL ON DATABASE postgres, template1 FROM PUBLIC;
