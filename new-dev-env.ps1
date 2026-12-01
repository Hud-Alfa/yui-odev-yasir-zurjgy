# Creates .env from .env.example with a different random value for every empty entry.
# It never changes an existing .env and never prints a value. Only the current user can open
# the new file.
$ErrorActionPreference = 'Stop'
$target = Join-Path $PSScriptRoot '.env'
$volume = 'paysync_db-data'

if (Test-Path -LiteralPath $target) {
    Write-Host '.env already exists. Nothing was changed.'
    exit 1
}

# The passwords are stored in the volume when it is created, so new ones would not fit it.
$volumes = docker volume ls --format '{{.Name}}'
if ($LASTEXITCODE -ne 0) {
    Write-Host "Docker did not answer, so it is unknown whether the volume $volume exists. Nothing was created."
    exit 1
}

if ($volumes -ccontains $volume) {
    Write-Host "The volume $volume already exists and needs the passwords it was created with."
    Write-Host 'Restore the old .env, or remove the volume yourself if you do not need its data. Nothing was created.'
    exit 1
}

$random = [Security.Cryptography.RandomNumberGenerator]::Create()
$lines = foreach ($line in [IO.File]::ReadAllLines((Join-Path $PSScriptRoot '.env.example'))) {
    # Case-sensitive: with Turkish settings, -match does not find the letter I in A-Z.
    if ($line -cmatch '^[A-Z_]+=$') {
        $bytes = New-Object byte[] 32
        $random.GetBytes($bytes)
        # Keys have to be Base64. Passwords are hex, which is safe everywhere.
        if ($line -cmatch '_KEY=$') { $value = [Convert]::ToBase64String($bytes) }
        else { $value = [BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant() }
        "$line'$value'"
    }
    else { $line }
}
$random.Dispose()

# No byte order mark: Compose would read it as part of the first line.
$content = (New-Object Text.UTF8Encoding $false).GetBytes(($lines -join "`n") + "`n")

# Inherits nothing from the folder, which other local accounts may be able to read.
$security = New-Object Security.AccessControl.FileSecurity
$security.SetAccessRuleProtection($true, $false)
$security.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule (
    [Security.Principal.WindowsIdentity]::GetCurrent().User,
    [Security.AccessControl.FileSystemRights]::FullControl,
    [Security.AccessControl.AccessControlType]::Allow)))

$file = $null
$complete = $false
try {
    # CreateNew fails if the file has appeared since the check above. The file gets its access
    # rules when it is created, so it is never open to others, not even while it is empty.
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
    # Without a file here, this script did not create the one that is there.
    if ($file) {
        try { $file.Dispose() }
        finally { if (-not $complete) { Remove-Item -LiteralPath $target -Force } }
    }
}

Write-Host '.env was created. Keep it private: it holds every password and key.'
