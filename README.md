# PaySync

[English](#english) | [Türkçe](#türkçe)

## English

PaySync is an application for customer accounts and money transfers. The backend uses .NET 10 and PostgreSQL 18; the frontend uses React, TypeScript and Vite.

Documentation (English and Turkish): [architecture](docs/architecture.md), [API](docs/api.md), [database](docs/database.md), [security and limitations](docs/security.md), [testing](docs/testing.md).

### Backend

#### Requirements

- Docker with Compose
- PowerShell

You do not need the .NET SDK; the code is built in containers. The first run needs an internet connection. These steps were written for Windows and have not been tried on Linux or macOS.

#### Run

Start Docker, then run these commands in order from the repository root.

1. Create `.env` with random passwords and keys. Keep this file private. Do not delete it while you keep the database, because the database uses the same passwords.

   ```powershell
   .\new-dev-env.ps1
   ```

2. Start the database and apply the migrations:

   ```powershell
   docker compose run --rm migrate
   ```

3. Create the first admin. The password needs 12 to 128 characters, at least 5 of them different.

   ```powershell
   .\create-admin.ps1
   ```

4. Start the API and Mailpit. This can take a few minutes because the API is built first.

   ```powershell
   docker compose up -d --wait api mailpit
   ```

| Page | Address |
|---|---|
| Scalar (try the API) | http://localhost:8080/scalar |
| Mailpit (verification codes) | http://localhost:8025 |
| Readiness check | http://localhost:8080/health/ready |

If a port is in use, change it in `.env`, run the failed command again and use the new port in the address. Mailpit catches emails locally and does not deliver them. This setup is for local development only.

#### Release stack

The release stack runs the built images instead of the development setup: PostgreSQL, a one-time migration job, the API (production mode, non-root, no SDK), the web app (static files served by non-root nginx) and Mailpit. Run the commands from the repository root. If you have no `.env` yet, create it with step 1 above. The stack uses its own project name, `paysync-release`, and its own database volume, so it does not touch the development database.

1. Build and start everything. The first run builds the images and can take a few minutes.

   ```powershell
   docker compose -f compose.release.yaml up -d --build --wait
   ```

2. On the first start the stack creates a demo admin if there is no admin yet; later starts leave it alone. Sign in to the web app with `admin@example.com` and the password `adminşifresi`. These defaults are for local testing only: for a real setup, set `PAYSYNC_DEMO_ADMIN_EMAIL` and `PAYSYNC_DEMO_ADMIN_PASSWORD` in `.env` before the first start. The admin approves new customers on the admin screen of the web app.

| Page | Address |
|---|---|
| Web app | http://localhost:8188 |
| API readiness check | http://localhost:8180/health/ready |
| Mailpit (verification codes) | http://localhost:8126 |

Use `localhost`, not `127.0.0.1`, in the browser: the API accepts only the exact web address `http://localhost:8188`. Scalar and `/openapi/v1.json` are off in this stack and answer 404. The ports listen on 127.0.0.1 only and the connection is plain HTTP, so this is not an internet-facing setup. To change a port, set `PAYSYNC_RELEASE_WEB_PORT`, `PAYSYNC_RELEASE_API_PORT` or `PAYSYNC_RELEASE_MAILPIT_PORT` in `.env` and run step 1 again (the web app is rebuilt with the new API address). Stop it with `docker compose -f compose.release.yaml down`; adding `-v` also deletes its database.

**First try in the web app.** The session lives in one browser tab, so sign in as the admin in a second tab or a private window.

1. Open http://localhost:8188 and register a customer. Any address works; the mail stays in Mailpit.
2. Enter the six-digit code from Mailpit (http://localhost:8126).
3. In the other tab, sign in as the demo admin and approve the customer on the admin screen.
4. Sign in as the customer and set a PIN in the settings with your password and a new code from Mailpit.
5. Open two accounts, deposit money into one and transfer part of it to the other with the PIN.
6. Check the history, the transaction detail and the reports. To try a transfer to another person, register and approve a second customer.

#### Stop and start again

Stop the containers and keep the database. Adding `-v` also deletes the database.

```powershell
docker compose down
```

To start again, repeat step 4. If there are new migrations, run step 2 first. If the code changed while the API was running, restart it:

```powershell
docker compose restart api
```

#### Test

This command builds the code, runs all backend tests and checks the formatting. It uses a separate database.

```powershell
.\test.ps1
```

#### Load test

This measures transfers through the release images with [k6](https://k6.io) in a container. It runs in a separate project (`paysync-load`) with its own database, which the script removes at the end. It needs the `.env` from the run steps. The rate limits are raised for this run only; the release stack keeps its defaults. Results and the hardware they were measured on are in `load-tests/RESULTS.md`.

```powershell
.\load-tests\run.ps1
```

Optional: `-Users 40 -Seconds 120` sets the number of customers and the length of each of the two scenarios. `-Keep` keeps the load project for inspection; remove it with `docker compose -p paysync-load -f compose.release.yaml -f load-tests/compose.load.yaml down -v`.

### Frontend

#### Requirements

- Node.js 22.22.2 or later in the 22 line, 24.15.0 or later in the 24 line, or 26 and later (npm comes with it)
- The backend API running at `http://localhost:8080` (see Backend above)

#### Run

From the repository root:

```powershell
cd frontend
npm ci
npm run dev
```

Open http://localhost:5173. The dev server listens only on localhost and stops if port 5173 is taken, because the API allows only this origin. To use another API address, set `VITE_API_URL` in `frontend/.env.local` (never put secrets in `VITE_` variables).

The session token lives only in memory, so reloading the page asks you to sign in again.

Stop the dev server with `Ctrl+C`.

#### Test

From the `frontend` folder:

```powershell
npm run lint
npm run typecheck
npm test
npm run build
```

## Türkçe

PaySync, müşteri hesapları ve para transferleri için geliştirilmiş bir uygulamadır. Backend .NET 10 ve PostgreSQL 18, frontend React, TypeScript ve Vite kullanır.

Dokümanlar (İngilizce ve Türkçe): [mimari](docs/architecture.md), [API](docs/api.md), [veritabanı](docs/database.md), [güvenlik ve sınırlar](docs/security.md), [testler](docs/testing.md).

### Backend

#### Gereksinimler

- Docker ve Compose
- PowerShell

.NET SDK gerekmez, kod container içinde derlenir. İlk çalıştırmada internet bağlantısı gerekir. Bu adımlar Windows için yazıldı, Linux ve macOS'ta denenmedi.

#### Çalıştırma

Docker'ı başlatın, ardından komutları projenin ana klasöründe sırayla çalıştırın.

1. Rastgele parola ve anahtarlarla `.env` dosyasını oluşturun. Bu dosyayı kimseyle paylaşmayın. Veritabanı aynı parolaları kullandığı için, veritabanını sakladığınız sürece bu dosyayı silmeyin.

   ```powershell
   .\new-dev-env.ps1
   ```

2. Veritabanını başlatın ve migration'ları uygulayın:

   ```powershell
   docker compose run --rm migrate
   ```

3. İlk admin kullanıcısını oluşturun. Parola 12-128 karakter olmalı ve en az 5 farklı karakter içermelidir.

   ```powershell
   .\create-admin.ps1
   ```

4. API'yi ve Mailpit'i başlatın. Önce API derlendiği için bu işlem birkaç dakika sürebilir.

   ```powershell
   docker compose up -d --wait api mailpit
   ```

| Sayfa | Adres |
|---|---|
| Scalar (API'yi deneme) | http://localhost:8080/scalar |
| Mailpit (doğrulama kodları) | http://localhost:8025 |
| Hazır olma kontrolü | http://localhost:8080/health/ready |

Bir port kullanılıyorsa `.env` içinde değiştirin, hata veren komutu yeniden çalıştırın ve adreste yeni portu kullanın. Mailpit e-postaları yerelde yakalar, gerçek adreslere göndermez. Bu kurulum yalnızca yerel geliştirme içindir.

#### Teslim yığını

Teslim yığını geliştirme düzeninin yerine derlenmiş imajları çalıştırır: PostgreSQL, tek seferlik migration işi, API (production modunda, root olmayan kullanıcıyla, SDK'sız), web arayüzü (root olmayan nginx ile sunulan statik dosyalar) ve Mailpit. Komutları projenin ana klasöründe çalıştırın. Henüz `.env` yoksa yukarıdaki 1. adımla oluşturun. Yığın kendi proje adını (`paysync-release`) ve kendi veritabanı volume'unu kullanır, geliştirme veritabanına dokunmaz.

1. Her şeyi derleyin ve başlatın. İlk çalıştırmada imajlar derlenir, birkaç dakika sürebilir.

   ```powershell
   docker compose -f compose.release.yaml up -d --build --wait
   ```

2. Yığın ilk açılışta admin yoksa bir demo admin oluşturur; sonraki açılışlarda ona dokunmaz. Web arayüzüne `admin@example.com` ve `adminşifresi` parolasıyla girin. Bu varsayılanlar yalnızca yerel deneme içindir: gerçek bir kurulumda ilk açılıştan önce `.env` içinde `PAYSYNC_DEMO_ADMIN_EMAIL` ve `PAYSYNC_DEMO_ADMIN_PASSWORD` değerlerini değiştirin. Admin, yeni müşterileri web arayüzündeki admin ekranından onaylar.

| Sayfa | Adres |
|---|---|
| Web arayüzü | http://localhost:8188 |
| API hazır olma kontrolü | http://localhost:8180/health/ready |
| Mailpit (doğrulama kodları) | http://localhost:8126 |

Tarayıcıda `127.0.0.1` değil `localhost` kullanın: API yalnızca `http://localhost:8188` web adresine izin verir. Scalar ve `/openapi/v1.json` bu yığında kapalıdır, 404 döner. Portlar yalnızca 127.0.0.1'de dinler ve bağlantı düz HTTP'dir; internete açık bir kurulum değildir. Bir portu değiştirmek için `.env` içinde `PAYSYNC_RELEASE_WEB_PORT`, `PAYSYNC_RELEASE_API_PORT` veya `PAYSYNC_RELEASE_MAILPIT_PORT` ayarlayıp 1. adımı yeniden çalıştırın (web arayüzü yeni API adresiyle yeniden derlenir). `docker compose -f compose.release.yaml down` ile durdurun; `-v` eklerseniz veritabanı da silinir.

**Web arayüzünde ilk deneme.** Oturum tek bir tarayıcı sekmesinde tutulur; bu yüzden admin olarak ikinci bir sekmede veya gizli pencerede giriş yapın.

1. http://localhost:8188 adresini açın ve bir müşteri kaydedin. Herhangi bir adres olur; e-posta Mailpit'te kalır.
2. Mailpit'teki (http://localhost:8126) altı haneli kodu girin.
3. Diğer sekmede demo admin ile giriş yapın ve müşteriyi admin ekranından onaylayın.
4. Müşteri olarak giriş yapın ve ayarlardan parolanız ile Mailpit'e gelen yeni kodla PIN kurun.
5. İki hesap açın, birine para yükleyin ve bir kısmını PIN ile diğerine transfer edin.
6. Geçmişi, işlem detayını ve raporları inceleyin. Başka bir kişiye transferi denemek için ikinci bir müşteri kaydedip onaylayın.

#### Durdurma ve yeniden başlatma

Aşağıdaki komut container'ları durdurur, veritabanını korur. Komuta `-v` eklerseniz veritabanı da silinir.

```powershell
docker compose down
```

Yeniden başlatmak için 4. adımı tekrarlayın. Yeni migration varsa önce 2. adımı çalıştırın. API çalışırken kod değiştiyse API'yi yeniden başlatın:

```powershell
docker compose restart api
```

#### Test

Bu komut kodu derler, bütün backend testlerini çalıştırır ve kod biçimini kontrol eder. Ayrı bir veritabanı kullanır.

```powershell
.\test.ps1
```

#### Yük testi

Bu test, transferleri teslim imajlarıyla ve container içinde [k6](https://k6.io) ile ölçer. Ayrı bir projede (`paysync-load`) ve kendi veritabanında çalışır, betik sonunda bunları siler. Çalıştırma adımlarındaki `.env` gerekir. Rate limit'ler yalnızca bu koşuda yükseltilir; teslim yığını varsayılanlarında kalır. Sonuçlar ve ölçüldükleri donanım `load-tests/RESULTS.md` içindedir.

```powershell
.\load-tests\run.ps1
```

İsteğe bağlı: `-Users 40 -Seconds 120` müşteri sayısını ve iki senaryonun her birinin süresini belirler. `-Keep` yük projesini incelemek için bırakır; silmek için `docker compose -p paysync-load -f compose.release.yaml -f load-tests/compose.load.yaml down -v`.

### Frontend

#### Gereksinimler

- Node.js: 22 serisinde 22.22.2 veya üstü, 24 serisinde 24.15.0 veya üstü ya da 26 ve üstü (npm birlikte gelir)
- `http://localhost:8080` adresinde çalışan backend API (yukarıdaki Backend bölümü)

#### Çalıştırma

Depo kökünden:

```powershell
cd frontend
npm ci
npm run dev
```

http://localhost:5173 adresini açın. Geliştirme sunucusu yalnızca localhost'ta dinler ve 5173 portu doluysa başlamaz, çünkü API yalnızca bu adrese izin verir. Başka bir API adresi için `frontend/.env.local` dosyasında `VITE_API_URL` ayarlayın (`VITE_` değişkenlerine gizli bilgi koymayın).

Oturum token'ı yalnızca bellekte tutulur; sayfa yenilenince yeniden giriş istenir.

Geliştirme sunucusunu `Ctrl+C` ile durdurun.

#### Test

`frontend` klasöründen:

```powershell
npm run lint
npm run typecheck
npm test
npm run build
```
