param(
    [string]$DeviceId = 'emulator-5554',
    [ValidateRange(1024, 65535)][int]$ApiPort = 7241,
    [ValidateSet('Local', 'Production')][string]$Environment = 'Local'
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskSdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } elseif ($env:ANDROID_SDK_ROOT) {
    $env:ANDROID_SDK_ROOT
} else {
    Join-Path $env:USERPROFILE 'AppData\Local\Android\Sdk'
}
$taskAdb = Join-Path $taskSdk 'platform-tools\adb.exe'
if (-not (Test-Path -LiteralPath $taskAdb)) { throw 'Android SDK Platform-Tools nao encontrado.' }
$taskState = & $taskAdb -s $DeviceId get-state 2>$null
if ($LASTEXITCODE -ne 0 -or $taskState -ne 'device') {
    throw 'Inicie o emulador no Device Manager do Android Studio e tente novamente.'
}

if ($Environment -eq 'Production') {
    $taskConfigPath = Join-Path $taskRoot 'src\mobile\config\production.json'
    Write-Host 'Aplicativo conectado a https://onentrega.com.br (dados reais da VPS).'
} else {
    & "$PSScriptRoot\initialize-local-https.ps1"
    $taskCertificatePath = Join-Path $taskRoot 'work\https\localhost.pfx'
    $taskPasswordPath = Join-Path $taskRoot 'work\https\password.txt'
    $taskCertificate = [Security.Cryptography.X509Certificates.X509Certificate2]::new(
        $taskCertificatePath, [IO.File]::ReadAllText($taskPasswordPath),
        [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
    try {
        # Export only the public certificate. Never copy the PFX or its password to Flutter.
        $taskPublicBytes = $taskCertificate.Export([Security.Cryptography.X509Certificates.X509ContentType]::Cert)
        $taskPem = "-----BEGIN CERTIFICATE-----`n" +
            [Convert]::ToBase64String($taskPublicBytes, [Base64FormattingOptions]::InsertLineBreaks) +
            "`n-----END CERTIFICATE-----`n"
    } finally { $taskCertificate.Dispose() }
    $taskConfigPath = Join-Path $taskRoot 'work\mobile-local.json'
    $taskConfig = @{
        API_BASE_URL = "https://localhost:$ApiPort"
        LOCATION_SIMULATED = $DeviceId.StartsWith('emulator-')
        DEV_CA_BASE64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($taskPem))
    } | ConvertTo-Json
    [IO.File]::WriteAllText($taskConfigPath, $taskConfig, [Text.UTF8Encoding]::new($false))
    & $taskAdb -s $DeviceId reverse "tcp:$ApiPort" "tcp:$ApiPort"
    if ($LASTEXITCODE -ne 0) { throw 'Nao foi possivel encaminhar a API ao emulador.' }
}
$taskPreviousGradle = $env:GRADLE_USER_HOME
$env:GRADLE_USER_HOME = Join-Path $taskRoot 'work\gradle'
Push-Location (Join-Path $taskRoot 'src\mobile')
try {
    & "$PSScriptRoot\flutter.ps1" run --debug -d $DeviceId "--dart-define-from-file=$taskConfigPath"
    if ($LASTEXITCODE -ne 0) { throw 'Nao foi possivel iniciar o aplicativo.' }
} finally {
    Pop-Location
    $env:GRADLE_USER_HOME = $taskPreviousGradle
}
