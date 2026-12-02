# Security, assumptions and known limitations

[English](#english) | [Türkçe](#türkçe)

## English

### Controls

- Passwords are hashed by ASP.NET Core Identity. Five failed sign-ins lock the account for five minutes.
- The PIN is combined with a server-side key using HMAC before it is hashed, and the key is stored outside the database.
- A JWT is tied to a session in the database. The session, role and customer status are checked on every authenticated request, and signing out ends the session.
- Email codes expire after 10 minutes, can be used once and become invalid after five wrong attempts.
- Registration, sign-in, email code, PIN, transaction limit and payment endpoints are rate limited (defaults: 10 requests per IP and 30 per user per minute).
- Before TX2 locks the accounts, it recalculates the payment hash from the stored payment and compares it with the recorded hash. SHA-256 is used here to check integrity. It is not encryption or a signature.
- CORS allows only the configured web origin, without credentials. Responses that contain private data and the sign-in response are sent with `Cache-Control: no-store`.
- The application does not log passwords, PINs, tokens or email codes.
- Release images run as non-root users. The API image has no SDK and runs in Production mode, where Scalar and the OpenAPI document are off. The web image adds a Content Security Policy and other basic headers.
- On 2 December 2026, `dotnet list package --vulnerable` and `npm audit` reported no known vulnerabilities, and a pattern search of the tracked files and build output found no secrets. Container images were not scanned.

Use HTTPS outside local development. Both Compose stacks use HTTP and publish ports only on `127.0.0.1`.

### Assumptions

The assignment does not define these rules. They are project decisions, not legal requirements.

- TRY is the only currency. By default, a customer can have up to five open accounts.
- The system limit is 50,000 TRY per transaction and can be changed in the server settings. Customers can set a lower personal limit for transfers and withdrawals, but not for deposits. Both limits are checked again in TX2.
- A customer can sign in only after verifying the email address and being approved by an admin. A rejected email address cannot be used to register again.
- A suspended customer can sign in, read data and update the profile, but cannot move money. A recipient's customer status does not block an incoming transfer.
- A passive account cannot send or receive money, including deposits and withdrawals.
- National identity numbers are not collected. An email address does not prove who someone is.
- The release stack creates a demo admin with a documented default password for local testing. It must be changed through `.env` before any shared use.

### Known limitations

- **Not implemented:** account closure requests and PDF export. Accounts can only be set passive by an admin.
- **PIN:** Someone with both the customer's password and access to their mailbox can set a new PIN. Someone with the password and an active session can also try to guess a code without mailbox access. Five attempts per code and 10 PIN codes per 24 hours reduce this risk but do not remove it. That person could also use up the codes and block PIN setup for up to 24 hours. A fixed PIN is not a one-time code for a specific transaction, so it does not meet items 1.5 and 2.10 of the [OWASP Transaction Authorization Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Transaction_Authorization_Cheat_Sheet.html). Someone with a stolen JWT can lock the PIN with wrong attempts.
- **Transaction limit:** Anyone who knows the PIN and has an active session can raise the personal limit up to the system limit. The limit is per transaction, so a larger amount can be split.
- **Accounts and sessions:** There are no refresh tokens, and users cannot change their password or sign out of all sessions at once. Someone who knows an email address can temporarily lock its sign-in. Registering with someone else's address can stop its owner from registering later. The registration response also reveals whether an address is already registered.
- **Web client:** Keeping the JWT in memory protects it from being read out of storage, but it does not stop an XSS attack from using the session while the page is open. A rate-limit block is tracked per browser tab.
- **Recipients and audit:** Preparing a transfer shows whether the recipient account can receive money. A wrong `detailsHash` is rejected but not logged. Profile audit records do not keep the old name.
- **Email:** Codes wait in memory and may be lost if the process stops or sending fails; the user can request another one. Mailpit does not deliver mail, so it cannot prove that someone owns an address. A real mail server would also need mandatory TLS and authentication, which are not implemented.
- **Data integrity:** Ledger entries are not linked with signatures or MACs. Someone with enough database privileges can bypass the triggers and recalculate the hashes.
- **Keys and clocks:** Keep old PIN and email code keys under their original IDs for as long as they are needed. If a key is missing, its PINs or codes cannot be checked; if it is replaced under the same ID, valid ones are rejected. If the API clock is at least five minutes behind the database clock, preparing a payment fails with the default settings.
- **Database failures:** TX1 has no overall time limit and may take longer than the 10-second command timeout if the database stops responding. After a TX2 timeout, the connection may stay in use for a while. In rare cases, a cleanup error can hide the original error, or a late critical error may not be logged. Some failures were not tested, such as a commit that becomes visible only after the first check.
- **Load:** The PIN hash makes payment confirmation CPU-bound; see [testing.md](testing.md). Several large reports running together can use a lot of CPU, database time and temporary disk space, and history and reports have no separate rate limit. Suspending a customer may be delayed by payments already in progress.
- **Rate limiting:** Behind a reverse proxy, users may share one IP limit because the API does not process forwarded client addresses.

## Türkçe

### Önlemler

- Parolalar ASP.NET Core Identity ile hash'lenir. Beş başarısız giriş hesabı beş dakika kilitler.
- PIN, hash'lenmeden önce sunucu tarafındaki bir anahtarla HMAC'ten geçirilir; anahtar veritabanının dışında tutulur.
- JWT, veritabanındaki bir oturuma bağlıdır. Kimliği doğrulanmış her istekte oturum, rol ve müşteri durumu kontrol edilir; çıkış oturumu kapatır.
- E-posta kodlarının süresi 10 dakikada dolar, bir kez kullanılabilir ve beş yanlış denemeden sonra geçersiz olur.
- Kayıt, giriş, e-posta kodu, PIN, işlem limiti ve ödeme endpoint'lerinde istek sınırı vardır (varsayılan: dakikada IP başına 10, kullanıcı başına 30).
- TX2 hesapları kilitlemeden önce ödeme hash'ini kayıtlı ödemeden yeniden hesaplar ve kayıtlı hash ile karşılaştırır. Burada SHA-256 bütünlük kontrolü için kullanılır; şifreleme veya imza değildir.
- CORS yalnızca ayarlanan web origin'ine, kimlik bilgisi olmadan izin verir. Kişisel veri içeren cevaplar ve giriş cevabı `Cache-Control: no-store` ile gönderilir.
- Uygulama parola, PIN, token veya e-posta kodu loglamaz.
- Teslim imajları root olmayan kullanıcılarla çalışır. API imajında SDK yoktur ve Production modunda çalışır; Scalar ve OpenAPI belgesi kapalıdır. Web imajı Content Security Policy ve diğer temel başlıkları ekler.
- 2 Aralık 2026'da `dotnet list package --vulnerable` ve `npm audit` bilinen açık bulmadı; git'teki dosyalarda ve build çıktısında desen aramasıyla secret bulunmadı. Container imajları taranmadı.

Yerel geliştirme dışında HTTPS kullanın. İki Compose yığını da HTTP kullanır ve portları yalnızca `127.0.0.1` üzerinde açar.

### Varsayımlar

Ödev bu kuralları tanımlamıyor. Bunlar proje kararlarıdır, yasal gereklilik değildir.

- Tek para birimi TRY'dir. Bir müşterinin varsayılan olarak en fazla beş açık hesabı olabilir.
- Sistem limiti işlem başına 50.000 TRY'dir ve sunucu ayarlarından değiştirilebilir. Müşteriler transfer ve çekme için daha düşük bir kişisel limit belirleyebilir; yükleme için belirleyemez. İki limit TX2'de yeniden kontrol edilir.
- Müşteri ancak e-posta adresini doğruladıktan ve bir admin onayladıktan sonra giriş yapabilir. Reddedilen bir e-posta adresiyle yeniden kayıt olunamaz.
- Askıya alınmış müşteri giriş yapabilir, verilerini okuyabilir ve profilini güncelleyebilir, ama para hareket ettiremez. Alıcının müşteri durumu gelen transferi engellemez.
- Pasif bir hesap yükleme ve çekme dahil para gönderemez ve alamaz.
- TC kimlik numarası toplanmaz. E-posta adresi kimin olduğunu kanıtlamaz.
- Teslim yığını yerel deneme için, dokümanda yazan varsayılan parolayla bir demo admin oluşturur. Ortak kullanımdan önce `.env` üzerinden değiştirilmelidir.

### Bilinen sınırlar

- **Uygulanmayanlar:** hesap kapatma talepleri ve PDF dışa aktarma. Hesaplar yalnızca admin tarafından pasif yapılabilir.
- **PIN:** Hem müşterinin parolasını hem e-posta kutusunu ele geçiren biri yeni PIN kurabilir. Parolayı ve açık bir oturumu olan biri e-posta erişimi olmadan da kodu tahmin etmeyi deneyebilir. Kod başına beş deneme ve 24 saatte 10 PIN kodu bu riski azaltır ama ortadan kaldırmaz. Bu kişi kodları tüketip PIN kurmayı 24 saate kadar engelleyebilir. Sabit PIN, belirli bir işleme özel tek kullanımlık kod olmadığı için [OWASP Transaction Authorization Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Transaction_Authorization_Cheat_Sheet.html) 1.5 ve 2.10 maddelerini karşılamaz. Çalınmış bir JWT'ye sahip biri yanlış denemelerle PIN'i kilitleyebilir.
- **İşlem limiti:** PIN'i bilen ve açık oturumu olan biri kişisel limiti sistem limitine kadar yükseltebilir. Limit işlem başınadır; daha büyük bir tutar bölünerek gönderilebilir.
- **Hesaplar ve oturumlar:** Refresh token yoktur; kullanıcılar parolalarını değiştiremez ve bütün oturumlarını birden kapatamaz. Bir e-posta adresini bilen biri o adresin girişini geçici olarak kilitleyebilir. Başkasının adresiyle kayıt olmak, adresin sahibinin sonradan kayıt olmasını engelleyebilir. Kayıt cevabı adresin kayıtlı olup olmadığını da belli eder.
- **Web istemcisi:** JWT'yi bellekte tutmak onun depodan okunmasını önler, ama sayfa açıkken bir XSS saldırısının oturumu kullanmasını engellemez. İstek sınırı engeli tarayıcı sekmesi bazında izlenir.
- **Alıcılar ve denetim:** Transfer hazırlamak alıcı hesabın para alıp alamayacağını gösterir. Yanlış `detailsHash` reddedilir ama loglanmaz. Profil denetim kayıtları eski adı tutmaz.
- **E-posta:** Kodlar bellekte bekler; süreç durursa veya gönderim başarısız olursa kaybolabilir, kullanıcı yeni kod isteyebilir. Mailpit e-posta teslim etmez, bu yüzden adresin sahipliğini kanıtlamaz. Gerçek bir posta sunucusu zorunlu TLS ve kimlik doğrulama da gerektirir; bunlar uygulanmadı.
- **Veri bütünlüğü:** Defter kayıtları imza veya MAC ile birbirine bağlı değildir. Yeterli veritabanı yetkisi olan biri trigger'ları atlayıp hash'leri yeniden hesaplayabilir.
- **Anahtarlar ve saatler:** Eski PIN ve e-posta kodu anahtarlarını gerektiği sürece aynı kimlikleriyle saklayın. Bir anahtar yoksa ona ait PIN veya kodlar kontrol edilemez; aynı kimlikle değiştirilirse geçerli olanlar reddedilir. API saati veritabanı saatinin en az beş dakika gerisindeyse varsayılan ayarlarla ödeme hazırlama başarısız olur.
- **Veritabanı hataları:** TX1'in toplam süre sınırı yoktur; veritabanı yanıt vermezse 10 saniyelik komut zaman aşımından uzun sürebilir. TX2 zaman aşımından sonra bağlantı bir süre kullanımda kalabilir. Nadiren bir temizlik hatası asıl hatayı gizleyebilir veya geç gelen kritik bir hata loglanmayabilir. Bazı hatalar test edilmedi; örneğin ilk kontrolden sonra görünür hale gelen bir commit.
- **Yük:** PIN hash'i ödeme onayını CPU'ya bağlı hale getirir; bkz. [testing.md](testing.md). Aynı anda çalışan birkaç büyük rapor çok CPU, veritabanı süresi ve geçici disk kullanabilir; geçmiş ve raporların ayrı istek sınırı yoktur. Bir müşteriyi askıya almak, sürmekte olan ödemeler yüzünden gecikebilir.
- **İstek sınırı:** Ters proxy arkasında kullanıcılar tek bir IP sınırını paylaşabilir, çünkü API iletilen istemci adreslerini işlemez.
