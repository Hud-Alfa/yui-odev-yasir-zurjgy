# Architecture

[English](#english) | [Türkçe](#türkçe)

## English

PaySync manages customer accounts and money movements. Customers hold TRY accounts, deposit and withdraw money, transfer it to other accounts and read their history and reports. Admins approve customers, manage customer and account status and read system reports.

Deposits and withdrawals are simulated. There is no connection to a bank or payment provider.

### Scope of this delivery

| Area | State |
|---|---|
| Registration, email verification, customer approval, sign-in, PIN | Done |
| Accounts, deposits, withdrawals, transfers | Done |
| Transaction history and JSON reports | Done |
| Web interface for customers and admins | Done |
| Release images, release Compose stack, short load test | Done |
| Account closure requests and PDF export | Not implemented (planned, not part of the assignment) |

32 of the 39 planned endpoints are implemented. The seven missing ones are the account closure endpoints and the PDF export.

### Stack

- Backend: .NET 10, ASP.NET Core, EF Core 10 with Npgsql, PostgreSQL 18
- ASP.NET Core Identity for password hashing and lockout, JWT for access tokens
- OpenAPI with Scalar, available only in Development
- MailKit, with Mailpit as the local mail catcher
- Tests: xUnit v3 on Microsoft.Testing.Platform, run against a real PostgreSQL
- Frontend: React 19, TypeScript (strict), Vite 8, React Router, plain CSS with CSS Modules, Vitest with React Testing Library

### Backend layers

```mermaid
flowchart LR
    Api --> Application
    Api --> Infrastructure
    Infrastructure --> Application
    Infrastructure --> Domain
    Application --> Domain
```

| Project | Responsibility |
|---|---|
| `PaySync.Domain` | Entities, payment, PIN and account rules, error codes |
| `PaySync.Application` | Interfaces and models used by the API |
| `PaySync.Infrastructure` | EF Core, SQL and locking, migrations, Identity, email, payment processing and recovery |
| `PaySync.Api` | Endpoints, authentication, validation, error responses, OpenAPI |

The arrows are project references. The API references `Infrastructure` only to register its services. Unit tests check the dependency rules. There is no mediator or mapping library; a controller calls a service interface directly.

```text
backend/
  src/       the four projects
  tests/     unit and integration tests
  db/        database roles and base privileges
  scripts/   build, test and startup steps that run in containers
frontend/    React app
load-tests/  k6 scenarios, reconciliation SQL, results
compose.yaml          development environment
compose.test.yaml     isolated test environment
compose.release.yaml  release stack built from the release images
```

### Moving money

Every payment is recorded before any money moves. This takes two database transactions:

1. **TX1** records a `Pending` payment. For a transfer or withdrawal, it also marks the authorization as used, in the same transaction.
2. **TX2** locks the payment, the customer who started it and the customer accounts. It checks the rules against the locked rows. If they pass, it updates the balances, writes two ledger entries and marks the payment `Succeeded`. If a business rule fails, it marks the payment `Failed` and writes no ledger entries.

Transfers and withdrawals are prepared first. The response shows the stored details and their hash. Within five minutes, the customer confirms them with the PIN and that hash. Preparing a payment moves no money and creates no transaction.

```mermaid
sequenceDiagram
    participant C as Client
    participant A as API
    participant D as PostgreSQL
    C->>A: Prepare transfer
    A->>D: Store fixed details and hash
    A-->>C: Authorization
    C->>A: Confirm with PIN and hash
    A->>D: TX1: check PIN, use authorization, insert Pending
    A->>D: TX2: lock, check, post to ledger, set result
    A-->>C: Result and transaction number
```

**Repeated requests.** Deposits require an `Idempotency-Key`. Transfers and withdrawals use the authorization ID instead. Once the payment has a result, repeating the request returns that result and moves no more money. While the payment is pending, a repeat gets `409`. Reusing a deposit key for a different request gets `422`.

**Concurrent requests.** TX2 locks customer accounts in ID order, which prevents opposite transfers from deadlocking on them. If PostgreSQL still reports a deadlock (`40P01`), the transaction is retried at most twice, each time with a new `DbContext`. A lock timeout (`55P03`) is not retried and returns `503`; the client can safely repeat the same request with the same key or authorization.

**Unknown results.** A lost response to a commit does not prove that the commit failed. Before continuing, the API reads the stored payment by its ID; if it cannot find out, it returns `503`. If saving a wrong PIN attempt has an unknown result, the API also returns `503` and does not retry.

**Recovery.** A background worker marks payments that have been pending for more than two minutes as `Failed`. It never moves money. The worker and TX2 lock the same payment row and check its status, so only one of them can set the final result.

Time limits: `lock_timeout` 3 s, command timeout 10 s, TX2 limit 20 s, recovery after 120 s, checked every 30 s in batches of 50. These are configurable starting values; the load test in [testing.md](testing.md) is the only measurement behind them.

### Web interface

The frontend talks only to the public API; it has no business rules of its own beyond input checks.

- **Customer:** register, verify the email code, sign in, dashboard with account cards, total balance and income/expense chart, open an account, account detail with filtered and paged history, a history page for one account at a time, transaction detail, transfer, deposit and withdrawal with PIN confirmation, reports for all or one account, PIN setup, personal limit and profile settings, light and dark theme.
- **Admin:** customer lists by status with approve, reject, suspend and reactivate, account active/passive, system reports (summary, daily/weekly/monthly periods, transaction statistics). Admins cannot start payments.

Implementation notes:

- The JWT is kept in memory only. Reloading the page asks the user to sign in again.
- Browser storage holds the theme choice and the sidebar state (`localStorage`: `paysync.sidebar`, `collapsed` or `expanded`; any other value falls back to expanded) and, while a payment result is unknown, a recovery record in `sessionStorage`: `{userId, authorizationId, detailsHash}` for transfers and withdrawals, `{userId, accountId, key, body}` for deposits. It never holds the token or the PIN. The record lets the client repeat the same payment with the same key or authorization instead of starting a new one; it is removed on sign-out or when another user signs in.
- Period reports hide periods whose inflow, outflow and internal transfers are all zero. The filter runs in the client and compares amounts as integer minor units (BigInt), so totals are unchanged. When no period has activity the page shows an empty state.
- Amounts stay strings end to end. Totals and percentages use `BigInt` on minor units, never floating point.
- A newer request always wins: a late response to an older filter or page never overwrites newer data.
- The dev server and the release web app are the only CORS origins the API accepts; credentials are not sent.

## Türkçe

PaySync müşteri hesaplarını ve para hareketlerini yönetir. Müşteriler TRY hesaplarına para yükler, para çeker, başka hesaplara transfer yapar, geçmişlerini ve raporlarını görür. Adminler müşterileri onaylar, müşteri ve hesap durumunu yönetir, sistem raporlarını okur.

Para yükleme ve çekme simülasyondur. Bir banka veya ödeme sağlayıcısına bağlantı yoktur.

### Bu teslimin kapsamı

| Alan | Durum |
|---|---|
| Kayıt, e-posta doğrulama, müşteri onayı, giriş, PIN | Tamam |
| Hesaplar, yükleme, çekme, transfer | Tamam |
| İşlem geçmişi ve JSON raporlar | Tamam |
| Müşteri ve admin için web arayüzü | Tamam |
| Teslim imajları, teslim Compose yığını, kısa yük testi | Tamam |
| Hesap kapatma talepleri ve PDF dışa aktarma | Uygulanmadı (planlandı, ödevde istenmiyor) |

Planlanan 39 endpoint'in 32'si yazıldı. Eksik yedisi hesap kapatma endpoint'leri ve PDF dışa aktarmadır.

### Teknolojiler

- Backend: .NET 10, ASP.NET Core, Npgsql ile EF Core 10, PostgreSQL 18
- Parola hash'i ve kilitleme için ASP.NET Core Identity, erişim token'ı için JWT
- Scalar ile OpenAPI, yalnızca Development ortamında
- MailKit; yerel e-posta yakalayıcı olarak Mailpit
- Testler: Microsoft.Testing.Platform üzerinde xUnit v3, gerçek PostgreSQL ile
- Frontend: React 19, TypeScript (strict), Vite 8, React Router, CSS Modules ile düz CSS, Vitest ve React Testing Library

### Backend katmanları

```mermaid
flowchart LR
    Api --> Application
    Api --> Infrastructure
    Infrastructure --> Application
    Infrastructure --> Domain
    Application --> Domain
```

| Proje | Sorumluluk |
|---|---|
| `PaySync.Domain` | Varlıklar; ödeme, PIN ve hesap kuralları; hata kodları |
| `PaySync.Application` | API'nin kullandığı arayüzler ve modeller |
| `PaySync.Infrastructure` | EF Core, SQL ve kilitler, migration'lar, Identity, e-posta, ödeme işleme ve kurtarma |
| `PaySync.Api` | Endpoint'ler, kimlik doğrulama, doğrulama, hata cevapları, OpenAPI |

Oklar proje referanslarıdır. API, `Infrastructure`'a yalnızca servislerini kaydetmek için başvurur. Bağımlılık kurallarını unit testler kontrol eder. Mediator veya mapping kütüphanesi yoktur; controller doğrudan bir servis arayüzünü çağırır.

```text
backend/
  src/       dört proje
  tests/     unit ve integration testleri
  db/        veritabanı rolleri ve temel yetkiler
  scripts/   container içinde çalışan build, test ve başlatma adımları
frontend/    React uygulaması
load-tests/  k6 senaryoları, mutabakat SQL'i, sonuçlar
compose.yaml          geliştirme ortamı
compose.test.yaml     yalıtılmış test ortamı
compose.release.yaml  teslim imajlarından kurulan yığın
```

### Para hareketi

Her ödeme, para hareket etmeden önce kaydedilir. Bunun için iki veritabanı transaction'ı kullanılır:

1. **TX1** `Pending` bir ödeme kaydeder. Transfer ve çekmede aynı transaction içinde yetkilendirmeyi de kullanılmış olarak işaretler.
2. **TX2** ödemeyi, başlatan müşteriyi ve müşteri hesaplarını kilitler. Kuralları kilitli satırlar üzerinde kontrol eder. Geçerse bakiyeleri günceller, iki defter kaydı yazar ve ödemeyi `Succeeded` yapar. Bir iş kuralı geçmezse ödemeyi `Failed` yapar ve defter kaydı yazmaz.

Transfer ve çekme önce hazırlanır. Cevap, saklanan bilgileri ve bunların hash'ini gösterir. Müşteri beş dakika içinde PIN ve bu hash ile onaylar. Hazırlama para hareket ettirmez ve işlem oluşturmaz.

```mermaid
sequenceDiagram
    participant C as İstemci
    participant A as API
    participant D as PostgreSQL
    C->>A: Transferi hazırla
    A->>D: Sabit bilgileri ve hash'i sakla
    A-->>C: Yetkilendirme
    C->>A: PIN ve hash ile onayla
    A->>D: TX1: PIN kontrolü, yetkilendirmeyi kullan, Pending ekle
    A->>D: TX2: kilitle, kontrol et, deftere yaz, sonucu kaydet
    A-->>C: Sonuç ve işlem numarası
```

**Tekrarlanan istekler.** Para yükleme `Idempotency-Key` ister. Transfer ve çekmede bunun yerine yetkilendirme kimliği kullanılır. Ödemenin sonucu belliyse isteği tekrarlamak aynı sonucu döner ve tekrar para hareket ettirmez. Ödeme beklemedeyken tekrar `409` alır. Bir yükleme anahtarını farklı bir istekle kullanmak `422` döner.

**Eşzamanlı istekler.** TX2 müşteri hesaplarını kimlik sırasıyla kilitler; bu, karşılıklı transferlerin birbirini kilitlemesini önler. PostgreSQL yine de deadlock (`40P01`) bildirirse transaction her seferinde yeni bir `DbContext` ile en fazla iki kez tekrarlanır. Kilit zaman aşımı (`55P03`) tekrarlanmaz ve `503` döner; istemci aynı isteği aynı anahtar veya yetkilendirmeyle güvenle tekrarlayabilir.

**Sonucu bilinmeyen işlemler.** Commit cevabının kaybolması commit'in başarısız olduğunu kanıtlamaz. API devam etmeden önce kayıtlı ödemeyi kimliğiyle okur; öğrenemezse `503` döner. Yanlış PIN denemesinin kaydedilip kaydedilmediği bilinmiyorsa da `503` döner ve tekrar denemez.

**Kurtarma.** Bir arka plan işi, iki dakikadan uzun süre beklemede kalan ödemeleri `Failed` yapar. Hiçbir zaman para hareket ettirmez. Bu iş ve TX2 aynı ödeme satırını kilitleyip durumunu kontrol eder; bu yüzden son sonucu yalnızca biri yazabilir.

Süre sınırları: `lock_timeout` 3 sn, komut zaman aşımı 10 sn, TX2 sınırı 20 sn, kurtarma 120 sn sonra, 30 sn'de bir, 50'lik gruplarla. Bunlar ayarlanabilir başlangıç değerleridir; arkalarındaki tek ölçüm [testing.md](testing.md) içindeki yük testidir.

### Web arayüzü

Frontend yalnızca açık API ile konuşur; girdi kontrolleri dışında kendi iş kuralı yoktur.

- **Müşteri:** kayıt, e-posta kodu doğrulama, giriş; hesap kartları, toplam bakiye ve gelir/gider grafiği olan panel; hesap açma; filtreli ve sayfalı geçmişiyle hesap detayı; hesap seçerek geçmiş sayfası; işlem detayı; PIN onaylı transfer, yükleme ve çekme; tüm hesaplar veya tek hesap için raporlar; PIN kurma, kişisel limit ve profil ayarları; açık ve koyu tema.
- **Admin:** duruma göre müşteri listeleri ve onaylama, reddetme, askıya alma, yeniden açma; hesabı aktif/pasif yapma; sistem raporları (özet, günlük/haftalık/aylık dönemler, işlem istatistikleri). Adminler ödeme başlatamaz.

Uygulama notları:

- JWT yalnızca bellekte tutulur. Sayfa yenilenince yeniden giriş istenir.
- Tarayıcı deposunda tema tercihi ve kenar çubuğu durumu (`localStorage`: `paysync.sidebar`, `collapsed` veya `expanded`; başka bir değer açık sayılır) ve ödeme sonucu bilinmiyorken `sessionStorage` içinde bir kurtarma kaydı tutulur: transfer ve çekmede `{userId, authorizationId, detailsHash}`, yüklemede `{userId, accountId, key, body}`. Token ve PIN hiçbir zaman tutulmaz. Bu kayıt sayesinde istemci yeni bir ödeme başlatmak yerine aynı ödemeyi aynı anahtar veya yetkilendirmeyle tekrarlar; çıkışta veya başka bir kullanıcı girince silinir.
- Dönem raporlarında giriş, çıkış ve iç transferi 0 olan dönemler gösterilmez. Filtre istemcide çalışır, tutarları kuruş cinsinden BigInt olarak karşılaştırır; toplamlar değişmez. Hareketli dönem yoksa boş durum gösterilir.
- Tutarlar baştan sona string kalır. Toplamlar ve yüzdeler kuruş üzerinden `BigInt` ile hesaplanır, kayan noktalı sayı kullanılmaz.
- Her zaman en yeni istek kazanır: eski bir filtre veya sayfanın geç gelen cevabı yeni veriyi ezmez.
- API yalnızca geliştirme sunucusunu ve teslim web uygulamasını CORS origin'i olarak kabul eder; kimlik bilgisi (cookie) gönderilmez.
