#!/usr/bin/env bash
# Container giriş noktası: verify, migrate, serve ve create-admin.
# create-admin parolayı stdin'den Base64 okur, bkz. create-admin.ps1.
set -euo pipefail

# Secret'lar düz shell değişkeni olarak tutulur, build onları miras almaz. init ve bu shell
# onları yine de /proc/<pid>/environ'da gösterir; aynı kullanıcının süreçleri okuyabilir.
secrets=(PGPASSWORD Jwt__SigningKey CodeKeys__Keys__k1 PinKeys__Keys__k1 PAYSYNC_ADMIN_EMAIL PAYSYNC_ADMIN_PASSWORD)
export -n "${secrets[@]}"

if [ "${1:-}" = create-admin ]; then
    if [ -t 0 ]; then
        echo "error: there is no password on stdin, run create-admin.ps1" >&2
        exit 64
    fi
    # Build'den önce okunur, başka süreç okuyamasın. Yalnızca BOM'u ve PowerShell'in ekleyebildiği satır
    # sonunu siler; Base64 olmayan başka her şey hatadır.
    PAYSYNC_ADMIN_PASSWORD=$(LC_ALL=C sed -E '1s/^(\xEF\xBB\xBF)+//; s/\r$//' | base64 --decode)
    if [ -z "$PAYSYNC_ADMIN_PASSWORD" ]; then
        echo "error: the password on stdin is empty" >&2
        exit 64
    fi
fi

if [ "${1:-}" = serve ]; then
    # Yeniden başlayan container dosyalarını korur; run_api içindeki exec temizleyecek süreç bırakmaz.
    rm -rf -- /tmp/paysync-serve.*
    work=$(mktemp -d /tmp/paysync-serve.XXXXXXXXXX)
else
    work=$(mktemp -d)
fi

build() {
    dotnet build --nologo -m:1
    dotnet tool restore
    dotnet ef migrations bundle --no-build --project src/PaySync.Infrastructure --output "$work/efbundle"
}

verify() {
    build
    local filter=()
    if [ -n "${PAYSYNC_TEST_FILTER:-}" ]; then
        # En az test sayısı bütün koşu içindir. Tek bir projede eşleşme olmaması (çıkış kodu 8) sorun değil.
        # "=" değerin ayrı bir seçenek sayılmasını önler.
        filter=(--minimum-expected-tests 1 -- --ignore-exit-code 8 "--filter-method=$PAYSYNC_TEST_FILTER")
    fi
    PAYSYNC_TEST_BUNDLE="$work/efbundle" dotnet test --no-build "${filter[@]}"

    # Entegrasyon testleri Api'yi alt süreç olarak başlatır.
    for pid in /proc/[0-9]*; do
        if grep -qsa 'PaySync\.Api\.dll' "$pid/cmdline"; then
            echo "error: Api process ${pid#/proc/} is still running after the tests" >&2
            exit 1
        fi
    done
    echo "No Api process left behind."

    if [ ${#filter[@]} -gt 0 ]; then
        echo "The filtered tests passed. This was not a full run."
        return
    fi

    dotnet format --verify-no-changes --no-restore
    echo "All checks passed."
}

migrate() {
    build
    # PAYSYNC_MIGRATOR_CONNECTION ve PGPASSWORD okunur, komut satırında secret kalmaz.
    PGPASSWORD="$PGPASSWORD" "$work/efbundle"
}

# Bu shell'in yerine Api geçer; secret'lar yeniden yalnızca ona verilir.
run_api() {
    dotnet publish src/PaySync.Api --nologo -m:1 -c Release -o "$work/app"
    # appsettings.json çalışma dizininden okunur.
    cd "$work/app"
    export "${secrets[@]}"
    exec dotnet PaySync.Api.dll "$@"
}

# Host ağacı salt okunur bağlanır; Windows bin/obj'u bu build'e sızmamalı.
tar -C /src --exclude=bin --exclude=obj -cf - . | tar -C "$work" -xmf -
cd "$work"

case "${1:-}" in
    verify) verify ;;
    migrate) migrate ;;
    serve) run_api ;;
    create-admin) run_api create-admin ;;
    *)
        echo "usage: container.sh verify|migrate|serve|create-admin" >&2
        exit 64
        ;;
esac
