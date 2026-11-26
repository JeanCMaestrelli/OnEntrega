$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskPreviousConnection = $env:ONENTREGA_TEST_ADMIN_CS
Push-Location $taskRoot
try {
    if (-not $env:ONENTREGA_TEST_ADMIN_CS) {
        if (-not (Test-Path -LiteralPath '.env')) { throw 'Execute scripts/initialize-local.ps1 primeiro.' }
        $taskConfig = Get-Content -LiteralPath '.env' -Raw | ConvertFrom-StringData
        $env:ONENTREGA_TEST_ADMIN_CS = "Host=localhost;Port=54329;Database=onentrega;Username=onentrega_migrator;Password=$($taskConfig.POSTGRES_PASSWORD)"
    }
    & "$PSScriptRoot\dotnet.ps1" test src/backend/OnEntrega.sln --logger 'trx;LogFileName=backend.trx' --results-directory work/test-results
    if ($LASTEXITCODE -ne 0) { throw 'Os testes do backend falharam.' }
} finally {
    $env:ONENTREGA_TEST_ADMIN_CS = $taskPreviousConnection
    Pop-Location
}
