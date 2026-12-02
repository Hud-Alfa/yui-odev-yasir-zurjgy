# .env.example'dan .env üretir; her boş girdiye farklı rastgele değer verir. Var olan .env'i asla
# değiştirmez ve hiçbir değeri yazdırmaz. Yeni dosyayı yalnızca mevcut kullanıcı açabilir.
$ErrorActionPreference = 'Stop'
$target = Join-Path $PSScriptRoot '.env'
$volumeNames = 'paysync_db-data', 'paysync-release_db-data'

if (Test-Path -LiteralPath $target) {
    Write-Host '.env already exists. Nothing was changed.'
    exit 1
}

# Parolalar volume oluşturulurken içine yazılır; yenileri ona uymaz.
$volumes = docker volume ls --format '{{.Name}}'
if ($LASTEXITCODE -ne 0) {
    Write-Host 'Docker did not answer, so it is unknown whether the database volumes exist. Nothing was created.'
    exit 1
}

$existing = @($volumeNames | Where-Object { $volumes -ccontains $_ })
if ($existing) {
    Write-Host "The volume $($existing -join ', ') already exists and needs the passwords it was created with."
    Write-Host 'Restore the old .env, or remove the volume yourself if you do not need its data. Nothing was created.'
    exit 1
}

$random = [Security.Cryptography.RandomNumberGenerator]::Create()
$lines = foreach ($line in [IO.File]::ReadAllLines((Join-Path $PSScriptRoot '.env.example'))) {
    # Büyük/küçük harfe duyarlı: Türkçe ayarlarda -match, A-Z içinde I harfini bulamaz.
    if ($line -cmatch '^[A-Z_]+=$') {
        $bytes = New-Object byte[] 32
        $random.GetBytes($bytes)
        # Anahtarlar Base64 olmalı. Parolalar hex, her yerde güvenli.
        if ($line -cmatch '_KEY=$') { $value = [Convert]::ToBase64String($bytes) }
        else { $value = [BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant() }
        "$line'$value'"
    }
    else { $line }
}
$random.Dispose()

# BOM yok: Compose onu ilk satırın parçası sanardı.
$content = (New-Object Text.UTF8Encoding $false).GetBytes(($lines -join "`n") + "`n")

# Klasörden hiçbir şey miras almaz; klasörü başka yerel hesaplar okuyabilir.
$security = New-Object Security.AccessControl.FileSecurity
$security.SetAccessRuleProtection($true, $false)
$security.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule (
    [Security.Principal.WindowsIdentity]::GetCurrent().User,
    [Security.AccessControl.FileSystemRights]::FullControl,
    [Security.AccessControl.AccessControlType]::Allow)))

$file = $null
$complete = $false
try {
    # CreateNew, yukarıdaki kontrolden sonra dosya belirmişse başarısız olur. Dosya erişim kurallarını
    # oluşturulurken alır, bu yüzden boşken bile başkalarına açık kalmaz.
    $mode = [IO.FileMode]::CreateNew
    $rights = [Security.AccessControl.FileSystemRights]::Write
    $share = [IO.FileShare]::None
    $options = [IO.FileOptions]::None
    if ($PSVersionTable.PSEdition -eq 'Core') {
        $file = [IO.FileSystemAclExtensions]::Create(
            [IO.FileInfo]$target, $mode, $rights, $share, 4096, $options, $security)
    }
    else {
        $file = New-Object IO.FileStream $target, $mode, $rights, $share, 4096, $options, $security
    }
    $file.Write($content, 0, $content.Length)
    $file.Flush()
    $complete = $true
}
finally {
    # Burada dosya yoksa, olanı bu script oluşturmamıştır.
    if ($file) {
        try { $file.Dispose() }
        finally { if (-not $complete) { Remove-Item -LiteralPath $target -Force } }
    }
}

Write-Host '.env was created. Keep it private: it holds every password and key.'
