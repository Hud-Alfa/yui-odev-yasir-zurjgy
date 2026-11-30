#!/usr/bin/env bash
# Container entry point: "verify" runs every check, "migrate" applies the migration bundle.
set -euo pipefail

# Keeps the password as a plain shell variable, so only the bundle inherits it. init and
# this shell still show it in /proc/<pid>/environ, which processes of the same user can read.
export -n PGPASSWORD

work=$(mktemp -d)

build() {
    dotnet build --nologo -m:1
    dotnet tool restore
    dotnet ef migrations bundle --no-build --project src/PaySync.Infrastructure --output "$work/efbundle"
}

verify() {
    build
    PAYSYNC_TEST_BUNDLE="$work/efbundle" dotnet test --no-build

    # The integration tests start the Api as a child process.
    for pid in /proc/[0-9]*; do
        if grep -qsa 'PaySync\.Api\.dll' "$pid/cmdline"; then
            echo "error: Api process ${pid#/proc/} is still running after the tests" >&2
            exit 1
        fi
    done
    echo "No Api process left behind."

    dotnet format --verify-no-changes --no-restore
    echo "All checks passed."
}

migrate() {
    build
    # Reads PAYSYNC_MIGRATOR_CONNECTION and PGPASSWORD, so no secret is on the command line.
    PGPASSWORD="$PGPASSWORD" "$work/efbundle"
}

# The host tree is mounted read-only, and its Windows bin/obj must not leak into this build.
tar -C /src --exclude=bin --exclude=obj -cf - . | tar -C "$work" -xmf -
cd "$work"

case "${1:-}" in
    verify) verify ;;
    migrate) migrate ;;
    *)
        echo "usage: container.sh verify|migrate" >&2
        exit 64
        ;;
esac
