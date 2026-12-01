# Backend'i Docker'da derler, test eder ve format kontrolü yapar, sonra başlattığı her şeyi kaldırır.
# -Filter yalnızca tam adı (Namespace.Class.Method) eşleşen testleri çalıştırır, örneğin '*AuthTests*'.
# Format kontrolünü atlar, eşleşme yoksa başarısız olur; tam koşunun yerini tutmaz.
param([string]$Filter)

# -p açık verilir, COMPOSE_PROJECT_NAME veya .env temizliği başka bir projeye yöneltemesin.
$compose = @('compose', '-p', 'paysync-test', '-f', (Join-Path $PSScriptRoot 'compose.test.yaml'))
$testExit = 1
$downExit = 1
# Yalnızca adı geçirilir; değeri hiçbir shell yorumlamaz. Boşken de atanır; ortamda kalan değer
# tam koşuyu filtreli koşuya çeviremez.
$oldFilter = $env:PAYSYNC_TEST_FILTER
$env:PAYSYNC_TEST_FILTER = $Filter

try {
    docker @compose run --rm tests
    $testExit = $LASTEXITCODE
}
finally {
    docker @compose down --volumes --remove-orphans
    $downExit = $LASTEXITCODE
    $env:PAYSYNC_TEST_FILTER = $oldFilter
}

# Başarısız temizlik de hatadır, ama testlerin sonucunu asla gizlemez.
if ($testExit -ne 0) { exit $testExit }
exit $downExit
