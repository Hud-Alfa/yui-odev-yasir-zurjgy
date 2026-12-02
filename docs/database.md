# Database

[English](#english) | [Türkçe](#türkçe)

## English

PostgreSQL 18. The schema has 13 tables: 9 application tables and 4 ASP.NET Core Identity tables (the planned closure request table is not part of this delivery). The full SQL generated from the migrations is in [schema.sql](schema.sql). [schema.dbml](schema.dbml) has the same tables, keys, indexes and references in DBML for diagram tools such as dbdiagram.io, which cannot read the triggers and functions in the SQL file. Database roles and base privileges are in `backend/db/`. This diagram leaves out the Identity helper tables, and `ledger_entries` also holds the system account's side of deposits and withdrawals.

```mermaid
erDiagram
    customers ||--o| users : "signs in as"
    customers ||--o{ accounts : owns
    users ||--o{ sessions : opens
    users ||--o{ verification_codes : receives
    users ||--o| pin_credentials : has
    users ||--o{ payment_authorizations : prepares
    accounts ||--o{ payment_authorizations : "source of"
    accounts |o--o{ payment_authorizations : "destination of"
    payment_authorizations |o--o| transactions : "used by"
    users ||--o{ transactions : starts
    accounts |o--o{ transactions : "source of"
    accounts |o--o{ transactions : "destination of"
    transactions ||--o{ ledger_entries : posts
    accounts ||--o{ ledger_entries : records
    users |o--o{ audit_logs : acts
```

![Full database diagram](dbschema.png)

The full diagram (13 tables), drawn with dbdiagram.io from [schema.dbml](schema.dbml).

### Integrity rules

- Money is stored as `numeric(19,2)`. It is never converted to a floating-point type.
- Every transaction has a unique reference number and a status: `Pending`, `Succeeded` or `Failed`.
- A successful payment has exactly one debit and one credit ledger entry. A deferred trigger checks this at commit.
- Triggers reject updates, deletes and truncation of ledger entries. The result of a finished payment cannot be changed. History is never deleted.
- Deposits and withdrawals move money against a system account, so the ledger always balances.
- Migrations run with a separate role. The API's role has only the privileges it needs.

### Migrations

| Migration | Adds |
|---|---|
| `CustomersAccounts` | Customers, accounts and the system account |
| `IdentitySessionsPinAudit` | Users, sessions, verification codes, PINs and audit logs |
| `PaymentsLedger` | Authorizations, transactions, ledger, triggers and privileges |
| `HistoryReportIndexes` | History and report indexes |

The migrations live in `backend/src/PaySync.Infrastructure/Persistence/Migrations` and are applied as a migration bundle by the `migrate` job in both Compose stacks.

### Indexes and query measurements

History indexes cover each account's outgoing and incoming transactions by date. Report indexes cover ledger entries and transaction dates.

These figures come from one development machine (Intel i5-12500H, NVMe SSD, Docker VM with 3.66 GiB of memory, PostgreSQL limited to 1 GiB). The test data had 500,000 transactions and about 950,000 ledger entries. History queries were measured with `EXPLAIN (ANALYZE, BUFFERS)` using the SQL and parameter types from the application; after warm-up, the median of five runs was taken. The measurement scripts are not part of this repository.

| Query, with custom plans | Before indexes | After indexes |
|---|---|---|
| History sorted by date | 53-104 ms | 0.23-1.39 ms |
| History sorted by amount, busy account | Similar to after indexes | 55-71 ms |

The cache was warmer in the second run, so the indexes do not explain the whole difference. Sorting a busy account by amount still reads many rows because there is no amount index. A cold cache and the cost of the indexes on writes have not been measured. These figures are not a capacity claim.

## Türkçe

PostgreSQL 18. Şemada 13 tablo vardır: 9 uygulama tablosu ve 4 ASP.NET Core Identity tablosu (planlanan kapatma talebi tablosu bu teslimde yok). Migration'lardan üretilen SQL'in tamamı [schema.sql](schema.sql) dosyasındadır. [schema.dbml](schema.dbml) aynı tabloları, anahtarları, indeksleri ve ilişkileri dbdiagram.io gibi diyagram araçları için DBML biçiminde içerir; bu araçlar SQL dosyasındaki trigger ve fonksiyonları okuyamaz. Veritabanı rolleri ve temel yetkiler `backend/db/` altındadır. İngilizce bölümdeki diyagram Identity yardımcı tablolarını göstermez; `ledger_entries` ayrıca yükleme ve çekmelerde sistem hesabı tarafını da tutar.

![Tam veritabanı diyagramı](dbschema.png)

Tam diyagram (13 tablo, [schema.dbml](schema.dbml) dosyasından dbdiagram.io ile çizildi).

### Bütünlük kuralları

- Para `numeric(19,2)` olarak saklanır ve hiçbir zaman kayan noktalı tipe çevrilmez.
- Her işlemin benzersiz bir referans numarası ve bir durumu vardır: `Pending`, `Succeeded` veya `Failed`.
- Başarılı bir ödemenin tam olarak bir borç ve bir alacak defter kaydı vardır. Bunu commit anında ertelenmiş (deferred) bir trigger kontrol eder.
- Trigger'lar defter kayıtlarının güncellenmesini, silinmesini ve truncate edilmesini reddeder. Biten bir ödemenin sonucu değiştirilemez. Geçmiş hiçbir zaman silinmez.
- Yükleme ve çekmeler bir sistem hesabına karşı yazılır; bu yüzden defter her zaman dengededir.
- Migration'lar ayrı bir rolle çalışır. API'nin rolünde yalnızca ihtiyaç duyduğu yetkiler vardır.

### Migration'lar

| Migration | Ekledikleri |
|---|---|
| `CustomersAccounts` | Müşteriler, hesaplar ve sistem hesabı |
| `IdentitySessionsPinAudit` | Kullanıcılar, oturumlar, doğrulama kodları, PIN'ler ve denetim kayıtları |
| `PaymentsLedger` | Yetkilendirmeler, işlemler, defter, trigger'lar ve yetkiler |
| `HistoryReportIndexes` | Geçmiş ve rapor indeksleri |

Migration'lar `backend/src/PaySync.Infrastructure/Persistence/Migrations` altındadır ve iki Compose yığınında da `migrate` işi tarafından migration bundle olarak uygulanır.

### İndeksler ve sorgu ölçümleri

Geçmiş indeksleri her hesabın giden ve gelen işlemlerini tarihe göre kapsar. Rapor indeksleri defter kayıtlarını ve işlem tarihlerini kapsar.

Bu rakamlar tek bir geliştirme makinesinden alınmıştır (Intel i5-12500H, NVMe SSD, 3,66 GiB belleğe sahip Docker VM, PostgreSQL 1 GiB ile sınırlı). Test verisinde 500.000 işlem ve yaklaşık 950.000 defter kaydı vardı. Geçmiş sorguları, uygulamanın SQL'i ve parametre tipleriyle `EXPLAIN (ANALYZE, BUFFERS)` kullanılarak ölçüldü; ısınmadan sonra beş koşunun medyanı alındı. Ölçüm script'leri bu depoda değildir.

| Sorgu (custom plan ile) | İndekslerden önce | İndekslerden sonra |
|---|---|---|
| Tarihe göre sıralı geçmiş | 53-104 ms | 0,23-1,39 ms |
| Tutara göre sıralı geçmiş, yoğun hesap | İndeksli hale yakın | 55-71 ms |

İkinci koşuda önbellek daha sıcaktı; bu yüzden farkın tamamı indekslerle açıklanamaz. Tutar indeksi olmadığı için yoğun bir hesabı tutara göre sıralamak hâlâ çok satır okur. Soğuk önbellek ve indekslerin yazma maliyeti ölçülmedi. Bu rakamlar bir kapasite iddiası değildir.
