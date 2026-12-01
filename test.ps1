# Builds, tests and format-checks the backend in Docker, then removes everything it started.
# -Filter runs only the tests whose full name (Namespace.Class.Method) matches, for example
# ./test.ps1 -Filter '*AuthTests*'. A * is allowed at both ends. It skips the format check and
# fails when nothing matches. It never replaces a full run.
param([string]$Filter)

# -p is explicit so COMPOSE_PROJECT_NAME or .env cannot point the cleanup at another project.
$compose = @('compose', '-p', 'paysync-test', '-f', (Join-Path $PSScriptRoot 'compose.test.yaml'))
$testExit = 1
$downExit = 1
# Passed by name only, so no shell ever parses the value. Also assigned when empty, so a value
# left in the environment cannot turn a full run into a filtered one.
$oldFilter = $env:PAYSYNC_TEST_FILTER
$env:PAYSYNC_TEST_FILTER = $Filter

try {
    docker @compose run --rm tests
    $testExit = $LASTEXITCODE
}
finally {
    # Also runs on Ctrl+C.
    docker @compose down --volumes --remove-orphans
    $downExit = $LASTEXITCODE
    $env:PAYSYNC_TEST_FILTER = $oldFilter
}

# A failed cleanup is an error too, but it never hides the result of the tests.
if ($testExit -ne 0) { exit $testExit }
exit $downExit
