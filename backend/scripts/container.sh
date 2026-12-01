#!/usr/bin/env bash
# Container entry point: "verify" runs every check, "migrate" applies the migration bundle,
# "serve" runs the Api and "create-admin" creates the first admin. It reads the password from
# stdin as Base64, see create-admin.ps1.
set -euo pipefail

# Keeps the secrets as plain shell variables, so the build does not inherit them. init and
# this shell still show them in /proc/<pid>/environ, which processes of the same user can read.
secrets=(PGPASSWORD Jwt__SigningKey CodeKeys__Keys__k1 PinKeys__Keys__k1 PAYSYNC_ADMIN_EMAIL PAYSYNC_ADMIN_PASSWORD)
export -n "${secrets[@]}"

if [ "${1:-}" = create-admin ]; then
    if [ -t 0 ]; then
        echo "error: there is no password on stdin, run create-admin.ps1" >&2
        exit 64
    fi
    # Before the build, so that nothing else can read it. Removes only the byte order marks and
    # the line end that PowerShell can add. Anything else that is not Base64 is an error.
    PAYSYNC_ADMIN_PASSWORD=$(LC_ALL=C sed -E '1s/^(\xEF\xBB\xBF)+//; s/\r$//' | base64 --decode)
    if [ -z "$PAYSYNC_ADMIN_PASSWORD" ]; then
        echo "error: the password on stdin is empty" >&2
        exit 64
    fi
fi

if [ "${1:-}" = serve ]; then
    # A restarted container keeps its files, and the exec in run_api leaves no one to clean up.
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
        # The minimum counts the whole run. A single project without a match (exit code 8) is
        # fine. With "=" the value cannot become an option of its own.
        filter=(--minimum-expected-tests 1 -- --ignore-exit-code 8 "--filter-method=$PAYSYNC_TEST_FILTER")
    fi
    PAYSYNC_TEST_BUNDLE="$work/efbundle" dotnet test --no-build "${filter[@]}"

    # The integration tests start the Api as a child process.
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
    # Reads PAYSYNC_MIGRATOR_CONNECTION and PGPASSWORD, so no secret is on the command line.
    PGPASSWORD="$PGPASSWORD" "$work/efbundle"
}

# Replaces this shell with the Api, which gets the secrets back.
run_api() {
    dotnet publish src/PaySync.Api --nologo -m:1 -c Release -o "$work/app"
    # appsettings.json is read from the working directory.
    cd "$work/app"
    export "${secrets[@]}"
    exec dotnet PaySync.Api.dll "$@"
}

# The host tree is mounted read-only, and its Windows bin/obj must not leak into this build.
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
