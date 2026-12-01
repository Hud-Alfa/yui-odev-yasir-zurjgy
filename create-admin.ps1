# Creates the first admin in the development database. Run the migrate job first.
# The password is typed hidden and reaches the container on stdin, so it never appears on a
# command line, in the container's configuration, in a file or in a log. Inside the container
# only the Api gets it as an environment variable.
$ErrorActionPreference = 'Stop'
$exit = 1
$pointer = [IntPtr]::Zero
$password = $null
$encoded = $null

try {
    $env:PAYSYNC_ADMIN_EMAIL = Read-Host 'Admin email'
    $password = Read-Host 'Admin password (12 to 128 characters, at least 5 different)' -AsSecureString
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($password)
    # Base64 is ASCII, and so is the pipe: container.sh rejects UTF-16, which a profile can set.
    $OutputEncoding = [Text.Encoding]::ASCII
    $encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(
        [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)))

    # compose.yaml names the email variable without a value, so no value is passed here.
    $encoded | docker compose -f (Join-Path $PSScriptRoot 'compose.yaml') run --rm -T create-admin
    $exit = $LASTEXITCODE
}
finally {
    # Also runs on an error and on Ctrl+C.
    Remove-Item Env:PAYSYNC_ADMIN_EMAIL -ErrorAction SilentlyContinue
    $encoded = $null
    if ($pointer -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
    if ($password) { $password.Dispose() }
}

exit $exit
