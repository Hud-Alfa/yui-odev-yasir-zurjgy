# API

[English](#english) | [Türkçe](#türkçe)

## English

Every endpoint except the health checks starts with `/api/v1`. In Development, Scalar at `/scalar` and the OpenAPI document at `/openapi/v1.json` list the fields, limits and responses. Both are off in the release stack and return `404`. A copy of the OpenAPI document, exported from the Development API, is in [openapi.json](openapi.json); it can be opened in any OpenAPI viewer without running the app.

To try the API in Scalar, sign in with `POST /auth/login` and put the `accessToken` in the Bearer field. It is valid for 30 minutes and is not saved, so it has to be entered again after a reload.

### Endpoints

| Group | Endpoints |
|---|---|
| Sign-in | `POST /auth/login`, `POST /auth/logout`, `POST /auth/email-verification`, `POST /auth/email-verification/resend` |
| Current user | `GET /me`, `POST /me/pin/codes`, `POST /me/pin`, `PUT /me/transaction-limit` |
| Customers | `POST /customers`, `GET /customers` (admin), `GET /customers/{id}`, `PUT /customers/{id}` |
| Customer status (admin) | `POST /customers/{id}/approve`, `/reject`, `/suspend`, `/reactivate` |
| Accounts | `POST /customers/{id}/accounts`, `GET /customers/{id}/accounts`, `GET /accounts/{id}`, `PATCH /accounts/{id}/status` (admin) |
| Payments | `POST /accounts/{id}/deposits`, `POST /transfers/authorizations`, `POST /withdrawals/authorizations`, `POST /payment-authorizations/{id}/confirm` |
| History | `GET /accounts/{id}/transactions`, `GET /transactions/{reference}` |
| Account report | `GET /reports/accounts/{id}/movements` |
| System reports (admin) | `GET /reports/summary`, `GET /reports/periods`, `GET /reports/transaction-stats` |
| Health | `GET /health/live`, `GET /health/ready` |

### First use

1. A customer registers with `POST /customers` and verifies the email address with the code shown in Mailpit.
2. An admin signs in and approves the customer.
3. The customer signs in, requests a PIN code and sets a six-digit PIN with the password and the code.
4. The customer opens an account and can then use the payment endpoints.

A PIN cannot be a run of equal, ascending or descending digits, such as `111111`, `123456` or `654321`. Five wrong PINs in a row lock it. It does not unlock by itself; the customer sets a new one with the password and a new email code. An admin cannot reset it.

### Access rules

- Only an admin can list customers, change customer or account status and read system reports. Admins cannot start payments.
- A customer gets `404` for another customer's account, profile or transaction. A transfer's recipient can see it only if it succeeded.
- Other customers' account numbers are masked, and so are accounts in admin views.

### Errors

Errors use `application/problem+json` with a stable `code` and a `traceId`. If a failed payment was recorded, the error also includes its `transactionReference`.

| Status | Meaning |
|---|---|
| `400` | Invalid input, invalid cursor, missing or invalid `Idempotency-Key` |
| `401`, `403` | Not signed in, or not allowed (also unverified, pending or rejected customers at sign-in) |
| `404` | Not found, or hidden from this user |
| `409` | Conflict with the current state, or the payment is still in progress (`Retry-After` is set) |
| `422` | A rule failed, such as insufficient funds, a limit or a wrong PIN |
| `429` | Rate limit reached |
| `500` | Unexpected error or failed integrity check |
| `503` | Temporarily unavailable; for a payment, repeat it with the same key or authorization |

### Paging and filters

Admin customer lists use offset paging: `page`, `pageSize` (default 20, at most 100), response `{items, page, pageSize, hasNext}` without a total count.

History uses cursor paging: `limit` (default 20, at most 100) and an opaque `cursor`, response `{items, nextCursor}`. Filters are date range, type, minimum and maximum amount, and sort order. A cursor only works with the account, filters and sort order it was created for and does not grant access. It is not a snapshot: a new transaction may fall on a page that was already read and appear only after a refresh.

### Reports

Report dates are days in the `Europe/Istanbul` time zone. `from` is included, `to` is not, and the maximum range is 366 days by default. Money totals come from the ledger and use posting times. Transaction statistics use creation times, so the two can differ for the same day. The success rate does not count pending transactions.

| Report | Content |
|---|---|
| `GET /reports/accounts/{id}/movements` | Opening and closing balance, money in and out, paged movements of one account |
| `GET /reports/summary` | Total deposits in, withdrawals out, internal transfers |
| `GET /reports/periods` | The same totals per day, week or month (`granularity=Daily/Weekly/Monthly`) |
| `GET /reports/transaction-stats` | Pending, succeeded and failed counts and the success rate |

### Money in JSON

Amounts are strings with at most two decimal places, for example `"1250.50"`. Amounts with more decimals are rejected, not rounded. The only currency is `TRY`.

## Türkçe

Sağlık kontrolleri dışındaki bütün endpoint'ler `/api/v1` ile başlar. Development ortamında `/scalar` adresindeki Scalar ve `/openapi/v1.json` belgesi alanları, sınırları ve cevapları listeler. Teslim yığınında ikisi de kapalıdır ve `404` döner. Development API'den alınmış OpenAPI belgesinin bir kopyası [openapi.json](openapi.json) dosyasındadır; uygulama çalıştırılmadan herhangi bir OpenAPI görüntüleyicide açılabilir.

API'yi Scalar'da denemek için `POST /auth/login` ile giriş yapın ve `accessToken` değerini Bearer alanına yazın. Token 30 dakika geçerlidir ve saklanmaz; sayfa yenilenince yeniden girilmelidir.

### Endpoint'ler

| Grup | Endpoint'ler |
|---|---|
| Giriş | `POST /auth/login`, `POST /auth/logout`, `POST /auth/email-verification`, `POST /auth/email-verification/resend` |
| Oturumdaki kullanıcı | `GET /me`, `POST /me/pin/codes`, `POST /me/pin`, `PUT /me/transaction-limit` |
| Müşteriler | `POST /customers`, `GET /customers` (admin), `GET /customers/{id}`, `PUT /customers/{id}` |
| Müşteri durumu (admin) | `POST /customers/{id}/approve`, `/reject`, `/suspend`, `/reactivate` |
| Hesaplar | `POST /customers/{id}/accounts`, `GET /customers/{id}/accounts`, `GET /accounts/{id}`, `PATCH /accounts/{id}/status` (admin) |
| Ödemeler | `POST /accounts/{id}/deposits`, `POST /transfers/authorizations`, `POST /withdrawals/authorizations`, `POST /payment-authorizations/{id}/confirm` |
| Geçmiş | `GET /accounts/{id}/transactions`, `GET /transactions/{reference}` |
| Hesap raporu | `GET /reports/accounts/{id}/movements` |
| Sistem raporları (admin) | `GET /reports/summary`, `GET /reports/periods`, `GET /reports/transaction-stats` |
| Sağlık | `GET /health/live`, `GET /health/ready` |

### İlk kullanım

1. Müşteri `POST /customers` ile kayıt olur ve Mailpit'te görünen kodla e-posta adresini doğrular.
2. Bir admin giriş yapar ve müşteriyi onaylar.
3. Müşteri giriş yapar, PIN kodu ister ve parola ile kodu kullanarak altı haneli PIN'ini kurar.
4. Müşteri bir hesap açar, ardından ödeme endpoint'lerini kullanabilir.

PIN aynı, artan veya azalan rakamlardan oluşamaz (`111111`, `123456`, `654321` gibi). Art arda beş yanlış PIN onu kilitler. Kilit kendiliğinden açılmaz; müşteri parola ve yeni bir e-posta koduyla yeni PIN kurar. Admin PIN sıfırlayamaz.

### Erişim kuralları

- Müşterileri listelemek, müşteri veya hesap durumunu değiştirmek ve sistem raporlarını okumak yalnızca admin içindir. Adminler ödeme başlatamaz.
- Müşteri, başka bir müşterinin hesabı, profili veya işlemi için `404` alır. Transferin alıcısı transferi yalnızca başarılıysa görür.
- Diğer müşterilerin hesap numaraları maskelenir; admin görünümlerinde de hesaplar maskelidir.

### Hatalar

Hatalar `application/problem+json` biçimindedir; sabit bir `code` ve `traceId` içerir. Başarısız bir ödeme kaydedildiyse hata, `transactionReference` değerini de içerir.

| Durum | Anlamı |
|---|---|
| `400` | Geçersiz girdi, geçersiz cursor, eksik veya geçersiz `Idempotency-Key` |
| `401`, `403` | Giriş yapılmamış veya izin yok (girişte doğrulanmamış, onay bekleyen veya reddedilmiş müşteriler de) |
| `404` | Bulunamadı veya bu kullanıcıdan gizli |
| `409` | Mevcut durumla çakışma veya ödeme hâlâ sürüyor (`Retry-After` gönderilir) |
| `422` | Bir kural sağlanmadı (yetersiz bakiye, limit, yanlış PIN gibi) |
| `429` | İstek sınırına ulaşıldı |
| `500` | Beklenmeyen hata veya bütünlük kontrolü hatası |
| `503` | Geçici olarak kullanılamıyor; ödemeyi aynı anahtar veya yetkilendirmeyle tekrarlayın |

### Sayfalama ve filtreler

Admin müşteri listeleri offset sayfalama kullanır: `page`, `pageSize` (varsayılan 20, en çok 100), cevap toplam sayı olmadan `{items, page, pageSize, hasNext}`.

Geçmiş cursor sayfalama kullanır: `limit` (varsayılan 20, en çok 100) ve opak `cursor`, cevap `{items, nextCursor}`. Filtreler tarih aralığı, tür, en az ve en çok tutar ve sıralamadır. Cursor yalnızca oluşturulduğu hesap, filtre ve sıralamayla çalışır ve erişim yetkisi vermez. Anlık görüntü (snapshot) değildir: yeni bir işlem önceden okunmuş bir sayfaya düşebilir ve ancak yenilemeden sonra görünür.

### Raporlar

Rapor tarihleri `Europe/Istanbul` saat dilimindeki günlerdir. `from` dahil, `to` hariçtir; en uzun aralık varsayılan olarak 366 gündür. Para toplamları defterden ve kayıt (posting) zamanlarından gelir. İşlem istatistikleri oluşturulma zamanlarını kullanır; bu yüzden aynı gün için ikisi farklı olabilir. Başarı oranı bekleyen işlemleri saymaz.

| Rapor | İçerik |
|---|---|
| `GET /reports/accounts/{id}/movements` | Bir hesabın açılış ve kapanış bakiyesi, giriş ve çıkışı, sayfalı hareketleri |
| `GET /reports/summary` | Toplam yükleme girişi, çekme çıkışı, iç transferler |
| `GET /reports/periods` | Aynı toplamlar günlük, haftalık veya aylık (`granularity=Daily/Weekly/Monthly`) |
| `GET /reports/transaction-stats` | Bekleyen, başarılı ve başarısız sayıları ve başarı oranı |

### JSON'da para

Tutarlar en fazla iki ondalık basamaklı string'dir, örneğin `"1250.50"`. Daha fazla ondalık içeren tutarlar yuvarlanmaz, reddedilir. Tek para birimi `TRY`'dir.
