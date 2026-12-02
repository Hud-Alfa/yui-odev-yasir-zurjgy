# Testing

[English](#english) | [Türkçe](#türkçe)

## English

### Backend

```powershell
.\test.ps1
```

The script starts PostgreSQL and a test container in a separate Compose project. It builds the solution, creates the migration bundle, runs the unit and integration tests, checks formatting and removes the test containers. Integration tests use PostgreSQL, not an in-memory database. Run only one copy at a time.

During development, you can run only some of the tests:

```powershell
.\test.ps1 -Filter '*PaymentTests*'
```

A filtered run skips the format check and fails if no tests match. It does not replace a full run.

The last full run on 2 December 2026 passed all 969 tests, with none skipped, no build warnings and no formatting changes. The tests cover, among other things:

- 100 concurrent withdrawals of 10 TRY from a 500 TRY account: 50 succeed and 50 fail
- opposite transfers, repeated deposits and confirmations, and deadlock retries
- a payment and the recovery worker trying to set the result at the same time
- lost commit responses and dropped database connections
- database privileges, triggers, and migrations on empty and existing databases
- history paging and filters, report day boundaries and access rules

After the concurrency tests were added, the payment tests (253 test cases) passed 20 times in a row. Repeated runs increase confidence, but they cannot prove that there are no race conditions.

In a separate copy, the account lock order and the deposit conflict handling were deliberately broken, and tests failed in both cases. With the lock order broken, the opposite-transfer test failed even with deadlock retries. With the conflict handling removed, the database's unique constraint still blocked duplicate deposits, but the API returned `500` instead of the expected response. The equivalent check for confirmations was not done.

Known flaky results: one sign-in concurrency test failed once on 1 December 2026, and two Npgsql timeouts appeared once when the backend and frontend tests ran at the same time. Both passed on the next runs; the causes were not found.

### Frontend

From the `frontend` folder:

```powershell
npm run lint
npm run typecheck
npm test
npm run build
```

The last run passed 205 tests. Under heavy CPU load (for example right after `.\test.ps1`) a few tests can hit the 5 s Vitest timeout; a rerun passes. They use Vitest and React Testing Library with a fake `fetch` and cover sign-in and registration, token handling and expired sessions, problem responses, payments with unknown results, amounts at the `numeric(19,2)` limit, history paging and the admin screens. There are no browser end-to-end tests. Sign-in, account and theme flows were tried by hand in a browser; the later screens were checked against the release stack over HTTP and only partly by hand.

### Load test

`load-tests/run.ps1` starts a separate copy of the release stack, runs two k6 transfer scenarios (40 users, 120 s each) and checks the ledger afterwards with `load-tests/reconcile.sql`. Results from one run on one machine, not a capacity claim:

| Scenario | Transfers/s | p50 | p95 | p99 | Error rate |
|---|---|---|---|---|---|
| Transfers between random accounts | 30.1 | 1.23 s | 2.39 s | 3.13 s | 0 % |
| All transfers to one account | 25.1 | 1.03 s | 4.32 s | 7.19 s | 0.27 % (`503`, recovered to `Failed`) |

The ledger reconciled after the run: no money was created or lost and no payment stayed pending. The API's CPU was the limit, most likely the PIN hash on confirmation. Setup, hardware and what was not measured are in [load-tests/RESULTS.md](../load-tests/RESULTS.md).

## Türkçe

### Backend

```powershell
.\test.ps1
```

Script, ayrı bir Compose projesinde PostgreSQL'i ve bir test container'ını başlatır. Solution'ı derler, migration bundle'ı oluşturur, unit ve integration testlerini çalıştırır, kod biçimini kontrol eder ve test container'larını kaldırır. Integration testleri bellek içi veritabanı değil PostgreSQL kullanır. Aynı anda yalnızca bir kopya çalıştırın.

Geliştirme sırasında yalnızca bazı testleri çalıştırabilirsiniz:

```powershell
.\test.ps1 -Filter '*PaymentTests*'
```

Filtreli koşu biçim kontrolünü atlar ve hiçbir test eşleşmezse başarısız olur. Tam koşunun yerine geçmez.

2 Aralık 2026'daki son tam koşuda 969 testin hepsi geçti; atlanan test, build uyarısı ve biçim değişikliği yoktu. Testler başka konuların yanında şunları kapsar:

- 500 TRY'lik bir hesaptan aynı anda 100 adet 10 TRY çekme: 50'si başarılı, 50'si başarısız
- karşılıklı transferler, tekrarlanan yükleme ve onaylar, deadlock tekrarları
- bir ödeme ile kurtarma işinin aynı anda sonucu yazmaya çalışması
- kaybolan commit cevapları ve kopan veritabanı bağlantıları
- veritabanı yetkileri, trigger'lar ve boş ya da dolu veritabanında migration'lar
- geçmiş sayfalama ve filtreleri, rapor gün sınırları ve erişim kuralları

Eşzamanlılık testleri eklendikten sonra ödeme testleri (253 test) art arda 20 kez geçti. Tekrarlı koşular güveni artırır ama yarış durumu olmadığını kanıtlayamaz.

Ayrı bir kopyada hesap kilit sırası ve yükleme çakışma işlemesi bilerek bozuldu; iki durumda da testler başarısız oldu. Kilit sırası bozulunca karşılıklı transfer testi deadlock tekrarlarına rağmen başarısız oldu. Çakışma işlemesi kaldırılınca veritabanının unique kısıtı çift yüklemeyi yine engelledi, ama API beklenen cevap yerine `500` döndü. Onaylar için aynı kontrol yapılmadı.

Bilinen kararsız sonuçlar: bir giriş eşzamanlılık testi 1 Aralık 2026'da bir kez başarısız oldu; backend ve frontend testleri aynı anda çalışırken iki Npgsql zaman aşımı bir kez görüldü. İkisi de sonraki koşularda geçti; nedenleri bulunamadı.

### Frontend

`frontend` klasöründen:

```powershell
npm run lint
npm run typecheck
npm test
npm run build
```

Son koşuda 205 test geçti. Yoğun CPU yükünde (örneğin `.\test.ps1` hemen ardından) birkaç test 5 sn Vitest zaman aşımına takılabilir; tekrar koşuda geçer. Testler sahte bir `fetch` ile Vitest ve React Testing Library kullanır; giriş ve kayıt, token yönetimi ve süresi dolan oturumlar, problem cevapları, sonucu bilinmeyen ödemeler, `numeric(19,2)` sınırındaki tutarlar, geçmiş sayfalama ve admin ekranlarını kapsar. Tarayıcıda uçtan uca test yoktur. Giriş, hesap ve tema akışları tarayıcıda elle denendi; sonraki ekranlar teslim yığınına karşı HTTP ile kontrol edildi ve elle denendi.

### Yük testi

`load-tests/run.ps1` teslim yığınının ayrı bir kopyasını başlatır, iki k6 transfer senaryosu çalıştırır (40 kullanıcı, her biri 120 sn) ve ardından defteri `load-tests/reconcile.sql` ile kontrol eder. Tek makinede tek koşunun sonuçlarıdır, kapasite iddiası değildir:

| Senaryo | Transfer/sn | p50 | p95 | p99 | Hata oranı |
|---|---|---|---|---|---|
| Rastgele hesaplar arası transfer | 30,1 | 1,23 sn | 2,39 sn | 3,13 sn | %0 |
| Bütün transferler tek hesaba | 25,1 | 1,03 sn | 4,32 sn | 7,19 sn | %0,27 (`503`, kurtarma ile `Failed`) |

Koşudan sonra defter mutabakatı tuttu: para yaratılmadı veya kaybolmadı ve beklemede ödeme kalmadı. Sınır API'nin CPU'suydu; büyük olasılıkla onaydaki PIN hash'i. Kurulum, donanım ve ölçülmeyenler [load-tests/RESULTS.md](../load-tests/RESULTS.md) içindedir.
