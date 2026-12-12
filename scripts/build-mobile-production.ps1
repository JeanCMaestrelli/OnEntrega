param([string]$SigningPropertiesPath = $env:ONENTREGA_ANDROID_KEY_PROPERTIES)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskConfigPath = Join-Path $taskRoot 'src\mobile\config\production.json'
$taskPreviousGradle = $env:GRADLE_USER_HOME
$taskPreviousSigning = $env:ONENTREGA_ANDROID_KEY_PROPERTIES
if ([string]::IsNullOrWhiteSpace($SigningPropertiesPath) -or -not (Test-Path -LiteralPath $SigningPropertiesPath)) {
    throw 'Informe -SigningPropertiesPath com o arquivo privado da assinatura de distribuicao.'
}
$env:ONENTREGA_ANDROID_KEY_PROPERTIES = (Resolve-Path -LiteralPath $SigningPropertiesPath).Path
$env:GRADLE_USER_HOME = Join-Path $taskRoot 'work\gradle'
Push-Location (Join-Path $taskRoot 'src\mobile')
try {
    & "$PSScriptRoot\flutter.ps1" build apk --release "--dart-define-from-file=$taskConfigPath"
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao gerar o APK de producao.' }
    Write-Host 'API: https://onentrega.com.br; GPS simulado desativado.'
    Write-Host 'APK gerado com a assinatura de distribuicao; confira com apksigner antes de publicar.'
} finally {
    Pop-Location
    $env:GRADLE_USER_HOME = $taskPreviousGradle
    $env:ONENTREGA_ANDROID_KEY_PROPERTIES = $taskPreviousSigning
}
