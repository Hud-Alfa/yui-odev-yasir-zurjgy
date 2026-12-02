#!/usr/bin/env bash
# Parola stdin'den Base64 gelir (bkz. create-admin.ps1); ortam dosyasına ve container yapılandırmasına yazılmaz.
# --if-missing: teslim yığınının demo admin'i; parola ortamdan gelir, admin zaten varsa hiçbir şey yapılmaz.
set -euo pipefail

if [ "${1:-}" = "--if-missing" ]; then
    if [ -z "${PAYSYNC_ADMIN_PASSWORD:-}" ]; then
        echo "error: PAYSYNC_ADMIN_PASSWORD is empty" >&2
        exit 64
    fi
    status=0
    output=$(dotnet PaySync.Api.dll create-admin 2>&1) || status=$?
    # Var olan admin'in parolası ezilmez; komut bu durumda AdminAlreadyExists ile çıkar.
    if [ "$status" -ne 0 ] && grep -q 'AdminAlreadyExists' <<<"$output"; then
        echo "An admin already exists, nothing was changed."
        exit 0
    fi
    echo "$output"
    exit "$status"
fi

if [ -t 0 ]; then
    echo "error: there is no password on stdin, run create-admin.ps1 -Release" >&2
    exit 64
fi
# BOM'u ve PowerShell'in ekleyebildiği satır sonunu siler; Base64 olmayan başka her şey hatadır.
PAYSYNC_ADMIN_PASSWORD=$(LC_ALL=C sed -E '1s/^(\xEF\xBB\xBF)+//; s/\r$//' | base64 --decode)
if [ -z "$PAYSYNC_ADMIN_PASSWORD" ]; then
    echo "error: the password on stdin is empty" >&2
    exit 64
fi
export PAYSYNC_ADMIN_PASSWORD
exec dotnet PaySync.Api.dll create-admin
