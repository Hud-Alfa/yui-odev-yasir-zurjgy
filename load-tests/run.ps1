# Yük ölçümü: teslim imajlarıyla ayrı bir Compose projesi (paysync-load, kendi volume'u) kurar, k6 ile iki
# senaryo koşar, defter mutabakatını kontrol eder ve yalnızca bu projeyi siler (-Keep silmez).
# Önce kökte ./new-dev-env.ps1 ile .env oluşturulmuş olmalı. Admin ve kullanıcı parolaları her koşuda
# rastgele üretilir, hiçbir dosyaya yazılmaz.
param([int]$Users = 40, [int]$Seconds = 90, [switch]$Keep)
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
$compose = @('compose', '-p', 'paysync-load',
    '-f', (Join-Path $root 'compose.release.yaml'), '-f', (Join-Path $PSScriptRoot 'compose.load.yaml'))

function New-Secret {
    $bytes = New-Object byte[] 18
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    $random.GetBytes($bytes)
    $random.Dispose()
    [Convert]::ToBase64String($bytes).Replace('+', 'a').Replace('/', 'b')
}

$env:ADMIN_EMAIL = 'admin@load.example.test'
$env:ADMIN_PASSWORD = New-Secret
$env:USER_PASSWORD = New-Secret
$env:PAYSYNC_ADMIN_EMAIL = $env:ADMIN_EMAIL
# Admin'i compose.release.yaml'daki demo-admin servisi bu bilgilerle oluşturur.
$env:PAYSYNC_DEMO_ADMIN_EMAIL = $env:ADMIN_EMAIL
$env:PAYSYNC_DEMO_ADMIN_PASSWORD = $env:ADMIN_PASSWORD
$env:USERS = "$Users"
$env:SECONDS = "$Seconds"
$exit = 1

try {
    docker @compose up -d --build --wait api mailpit
    if ($LASTEXITCODE -ne 0) { throw 'The stack did not start.' }

    docker @compose run --rm k6 run --quiet /scripts/load.js
    $exit = $LASTEXITCODE

    # Zaman aşımına uğrayan işlemler Pending kalır; recovery (120 sn sonra, 30 sn aralıkla) sonuçlandırır.
    Write-Host "`nPending transactions right after the load:"
    'SELECT count(*) FROM transactions WHERE status = $$Pending$$;' |
        docker @compose exec -T db sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -h 127.0.0.1 -U postgres -d paysync -XAt'
    Write-Host 'Waiting 170 seconds for recovery...'
    Start-Sleep -Seconds 170
    Write-Host "`n--- Ledger reconciliation ---"
    # Parola container ortamındadır; komut satırına yazılmaz.
    Get-Content -Raw (Join-Path $PSScriptRoot 'reconcile.sql') |
        docker @compose exec -T db sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -h 127.0.0.1 -U postgres -d paysync -X'
    if ($LASTEXITCODE -ne 0 -and $exit -eq 0) { $exit = $LASTEXITCODE }
}
finally {
    Remove-Item Env:ADMIN_EMAIL, Env:ADMIN_PASSWORD, Env:USER_PASSWORD, Env:PAYSYNC_ADMIN_EMAIL, Env:PAYSYNC_DEMO_ADMIN_EMAIL, Env:PAYSYNC_DEMO_ADMIN_PASSWORD, Env:USERS, Env:SECONDS -ErrorAction SilentlyContinue
    if (-not $Keep) { docker @compose down --volumes --remove-orphans }
}

exit $exit
