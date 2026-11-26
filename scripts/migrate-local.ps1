$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskPreviousConnection = $env:ConnectionStrings__Database
Push-Location $taskRoot
try {
    $taskConfig = Get-Content -LiteralPath '.env' -Raw | ConvertFrom-StringData
    $env:ConnectionStrings__Database = "Host=localhost;Port=54329;Database=onentrega;Username=onentrega_migrator;Password=$($taskConfig.POSTGRES_PASSWORD)"
    & "$PSScriptRoot\dotnet.ps1" tool restore
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao restaurar ferramentas.' }
    & "$PSScriptRoot\dotnet.ps1" ef database update --project src/backend/OnEntrega.Infrastructure --startup-project src/backend/OnEntrega.Api
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao aplicar migrations.' }
} finally {
    $env:ConnectionStrings__Database = $taskPreviousConnection
    Pop-Location
}
