# Builds, tests and format-checks the backend in Docker, then removes everything it started.
# -p is explicit so COMPOSE_PROJECT_NAME or .env cannot point the cleanup at another project.
$compose = @('compose', '-p', 'paysync-test', '-f', (Join-Path $PSScriptRoot 'compose.test.yaml'))
$testExit = 1
$downExit = 1

try {
    docker @compose run --rm tests
    $testExit = $LASTEXITCODE
}
finally {
    # Also runs on Ctrl+C.
    docker @compose down --volumes --remove-orphans
    $downExit = $LASTEXITCODE
}

# A failed cleanup is an error too, but it never hides the result of the tests.
if ($testExit -ne 0) { exit $testExit }
exit $downExit
