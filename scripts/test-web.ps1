param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskOriginalAdmin = $env:ONENTREGA_TEST_ADMIN_CS
$taskOriginalCertificate = $env:ONENTREGA_TEST_CERTIFICATE
$taskOriginalSecret = $env:ONENTREGA_TEST_CERTIFICATE_PASSWORD
$taskOriginalWeb = $env:ONENTREGA_WEB_PATH
$taskOriginalBrowserPath = $env:PLAYWRIGHT_BROWSERS_PATH
Push-Location $taskRoot
try {
    if (-not $env:ONENTREGA_TEST_ADMIN_CS) {
        $taskConfig = Get-Content -LiteralPath '.env' -Raw | ConvertFrom-StringData
        $env:ONENTREGA_TEST_ADMIN_CS = "Host=localhost;Port=54329;Database=onentrega;Username=onentrega_migrator;Password=$($taskConfig.POSTGRES_PASSWORD)"
    }
    & "$PSScriptRoot\initialize-local-https.ps1"
    $env:ONENTREGA_TEST_CERTIFICATE = Join-Path $taskRoot 'work\https\localhost.pfx'
    $env:ONENTREGA_TEST_CERTIFICATE_PASSWORD = Get-Content -LiteralPath 'work\https\password.txt' -Raw
    $env:ONENTREGA_WEB_PATH = Join-Path $taskRoot 'src\web'
    $env:PLAYWRIGHT_BROWSERS_PATH = Join-Path $taskRoot 'work\playwright-browsers'
    & "$PSScriptRoot\dotnet.ps1" run --project tests/OnEntrega.BrowserHost --configuration $Configuration
    if ($LASTEXITCODE -ne 0) { throw 'Os testes de navegador falharam.' }
} finally {
    $env:ONENTREGA_TEST_ADMIN_CS = $taskOriginalAdmin
    $env:ONENTREGA_TEST_CERTIFICATE = $taskOriginalCertificate
    $env:ONENTREGA_TEST_CERTIFICATE_PASSWORD = $taskOriginalSecret
    $env:ONENTREGA_WEB_PATH = $taskOriginalWeb
    $env:PLAYWRIGHT_BROWSERS_PATH = $taskOriginalBrowserPath
    Pop-Location
}
