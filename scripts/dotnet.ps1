$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_HOME = Join-Path $taskRoot 'work\dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot 'work\nuget\packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$taskLocalSdk = Join-Path $taskRoot '.tools\dotnet\dotnet.exe'
$taskExecutable = if (Test-Path -LiteralPath $taskLocalSdk) { $taskLocalSdk } else { 'dotnet' }
& $taskExecutable @args
exit $LASTEXITCODE
