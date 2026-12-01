-- Tek bir PaySync veritabanı için yetkiler; superuser olarak o veritabanına bağlıyken çalışır.
-- Yalnızca düz SQL: entegrasyon testleri bu dosyayı oluşturdukları her veritabanında çalıştırır.
DO $$
BEGIN
    EXECUTE format('REVOKE ALL ON DATABASE %I FROM PUBLIC', current_database());
    EXECUTE format('GRANT CONNECT ON DATABASE %I TO paysync_migrator, paysync_app', current_database());
END
$$;

REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE, CREATE ON SCHEMA public TO paysync_migrator;
GRANT USAGE ON SCHEMA public TO paysync_app;
