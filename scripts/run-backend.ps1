$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskPreviousConnection = $env:ConnectionStrings__Database
$taskPreviousEnvironment = $env:ASPNETCORE_ENVIRONMENT
$taskPreviousCertificatePath = $env:ASPNETCORE_Kestrel__Certificates__Default__Path
$taskPreviousCertificatePassword = $env:ASPNETCORE_Kestrel__Certificates__Default__Password
$taskPreviousBootstrapEmail = $env:Bootstrap__Email
$taskPreviousBootstrapPassword = $env:Bootstrap__Password
$taskPreviousGeoapifyKey = $env:Maps__Geoapify__ApiKey
Push-Location $taskRoot
try {
    $taskConfig = Get-Content -LiteralPath '.env' -Raw | ConvertFrom-StringData
    if ($taskConfig.GEOAPIFY_API_KEY) { $env:Maps__Geoapify__ApiKey = $taskConfig.GEOAPIFY_API_KEY }
    $env:ConnectionStrings__Database = "Host=localhost;Port=54329;Database=onentrega;Username=onentrega_app;Password=$($taskConfig.ONENTREGA_APP_PASSWORD)"
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $taskBootstrapPath = Join-Path $taskRoot 'work\platform-admin.credential.xml'
    if (-not $env:Bootstrap__Email -and -not $env:Bootstrap__Password -and (Test-Path -LiteralPath $taskBootstrapPath)) {
        $taskBootstrapCredential = Import-Clixml -LiteralPath $taskBootstrapPath
        $env:Bootstrap__Email = $taskBootstrapCredential.UserName
        $env:Bootstrap__Password = $taskBootstrapCredential.GetNetworkCredential().Password
    }
    & "$PSScriptRoot\initialize-local-https.ps1"
    $env:ASPNETCORE_Kestrel__Certificates__Default__Path = Join-Path $taskRoot 'work\https\localhost.pfx'
    $env:ASPNETCORE_Kestrel__Certificates__Default__Password = Get-Content -LiteralPath (Join-Path $taskRoot 'work\https\password.txt') -Raw
    & "$PSScriptRoot\dotnet.ps1" run --project src/backend/OnEntrega.Api --urls https://localhost:7241 -- @args
} finally {
    $env:ConnectionStrings__Database = $taskPreviousConnection
    $env:ASPNETCORE_ENVIRONMENT = $taskPreviousEnvironment
    $env:ASPNETCORE_Kestrel__Certificates__Default__Path = $taskPreviousCertificatePath
    $env:ASPNETCORE_Kestrel__Certificates__Default__Password = $taskPreviousCertificatePassword
    $env:Bootstrap__Email = $taskPreviousBootstrapEmail
    $env:Bootstrap__Password = $taskPreviousBootstrapPassword
    $env:Maps__Geoapify__ApiKey = $taskPreviousGeoapifyKey
    $taskBootstrapCredential = $null
    Pop-Location
}
