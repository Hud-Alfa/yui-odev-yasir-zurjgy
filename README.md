# PaySync

[English](#english) | [Türkçe](#türkçe)

## English

PaySync is an application for customer accounts and money transfers. The backend uses .NET 10 and PostgreSQL 18; the frontend uses React, TypeScript and Vite.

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
