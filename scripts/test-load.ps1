param([switch]$Smoke)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskPreviousAdmin = $env:ONENTREGA_TEST_ADMIN_CS
$taskPreviousCertificate = $env:ONENTREGA_TEST_CERTIFICATE
$taskPreviousPassword = $env:ONENTREGA_TEST_CERTIFICATE_PASSWORD
Push-Location $taskRoot
try {
    if (Get-NetTCPConnection -State Listen -LocalPort 7245 -ErrorAction SilentlyContinue) { throw 'A porta de testes 7245 já está em uso.' }
    $taskMode = if ($Smoke) { 'smoke' } else { 'full' }
    $taskDirectory = Join-Path $taskRoot ("work\load-test-" + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $taskMode)
    New-Item -ItemType Directory -Path $taskDirectory | Out-Null
    & "$PSScriptRoot\initialize-local-https.ps1"
    & "$PSScriptRoot\dotnet.ps1" build tests/OnEntrega.LoadTests -c Release *> (Join-Path $taskDirectory 'build.log')
    if ($LASTEXITCODE -ne 0) { throw "Falha na compilação. Consulte $taskDirectory\build.log" }
    $taskConfig = Get-Content -LiteralPath '.env' -Raw | ConvertFrom-StringData
    $env:ONENTREGA_TEST_ADMIN_CS = "Host=localhost;Port=54329;Database=onentrega;Username=onentrega_migrator;Password=$($taskConfig.POSTGRES_PASSWORD)"
    $env:ONENTREGA_TEST_CERTIFICATE = Join-Path $taskRoot 'work\https\localhost.pfx'
    $env:ONENTREGA_TEST_CERTIFICATE_PASSWORD = Get-Content -LiteralPath 'work\https\password.txt' -Raw
    $taskMachine = @{ at = (Get-Date).ToUniversalTime().ToString('O'); processors = [Environment]::ProcessorCount
        cpu = (Get-CimInstance Win32_Processor | Select-Object Name,NumberOfCores,NumberOfLogicalProcessors)
        memory = (Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory }
    $taskMachine | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskDirectory 'machine.json')
    Write-Output "Artefatos: $taskDirectory"
    $taskArguments = @('tests/OnEntrega.LoadTests/bin/Release/net10.0/OnEntrega.LoadTests.dll', '--run', $taskDirectory)
    if ($Smoke) { $taskArguments += '--smoke' }
    & "$PSScriptRoot\dotnet.ps1" @taskArguments
    if ($LASTEXITCODE -ne 0) { throw "A simulação encontrou falhas. Consulte $taskDirectory" }
} finally {
    $env:ONENTREGA_TEST_ADMIN_CS = $taskPreviousAdmin
    $env:ONENTREGA_TEST_CERTIFICATE = $taskPreviousCertificate
    $env:ONENTREGA_TEST_CERTIFICATE_PASSWORD = $taskPreviousPassword
    Pop-Location
}
