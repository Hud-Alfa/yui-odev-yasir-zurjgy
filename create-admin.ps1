# Geliştirme veritabanında (-Release ile teslim yığınında) ilk admin'i oluşturur; önce migrate işini çalıştırın. Parola gizli girilir ve
# container'a stdin ile ulaşır: komut satırında, container yapılandırmasında, dosyada ve logda görünmez.
# Container içinde ortam değişkenini yalnızca Api alır.
param([switch]$Release)
$ErrorActionPreference = 'Stop'
$exit = 1
$pointer = [IntPtr]::Zero
$password = $null
$encoded = $null

try {
    $env:PAYSYNC_ADMIN_EMAIL = Read-Host 'Admin email'
    $password = Read-Host 'Admin password (12 to 128 characters, at least 5 different)' -AsSecureString
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($password)
    # Base64 ASCII, pipe da öyle: container.sh, profilin ayarlayabildiği UTF-16'yı reddeder.
    $OutputEncoding = [Text.Encoding]::ASCII
    $encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(
        [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)))

    # Compose dosyaları e-posta değişkenini değersiz yazar, bu yüzden burada değer geçirilmez.
    $file = if ($Release) { 'compose.release.yaml' } else { 'compose.yaml' }
    $encoded | docker compose -f (Join-Path $PSScriptRoot $file) run --rm -T create-admin
    $exit = $LASTEXITCODE
}
finally {
    Remove-Item Env:PAYSYNC_ADMIN_EMAIL -ErrorAction SilentlyContinue
    $encoded = $null
    if ($pointer -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
    if ($password) { $password.Dispose() }
}

exit $exit
