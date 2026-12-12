$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskHost = $null
$taskOutput = $null
$taskErrors = $null
$taskPreviousGradle = $env:GRADLE_USER_HOME
Push-Location $taskRoot
try {
    if (Get-NetTCPConnection -State Listen -LocalPort 7243 -ErrorAction SilentlyContinue) {
        throw 'A porta 7243 já está em uso. Encerre o outro servidor de testes antes de continuar.'
    }
    & "$PSScriptRoot\initialize-local-https.ps1"
    & "$PSScriptRoot\dotnet.ps1" build tests/OnEntrega.BrowserHost *> work/mobile-flow-build.log
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar BrowserHost. Consulte work/mobile-flow-build.log.' }
    $taskConfig = Get-Content -LiteralPath '.env' -Raw | ConvertFrom-StringData
    $taskLocalSdk = Join-Path $taskRoot '.tools\dotnet\dotnet.exe'
    $taskExecutable = if (Test-Path -LiteralPath $taskLocalSdk) { $taskLocalSdk } else { 'dotnet' }
    $taskStart = [Diagnostics.ProcessStartInfo]::new($taskExecutable)
    $taskStart.WorkingDirectory = $taskRoot
    $taskStart.UseShellExecute = $false
    $taskStart.CreateNoWindow = $true
    $taskStart.RedirectStandardInput = $true
    $taskStart.RedirectStandardOutput = $true
    $taskStart.RedirectStandardError = $true
    $taskStart.ArgumentList.Add((Join-Path $taskRoot 'tests\OnEntrega.BrowserHost\bin\Debug\net10.0\OnEntrega.BrowserHost.dll'))
    $taskStart.ArgumentList.Add('--serve')
    $taskStart.ArgumentList.Add('--mobile-flow')
    $taskStart.Environment['ONENTREGA_TEST_ADMIN_CS'] = "Host=localhost;Port=54329;Database=onentrega;Username=onentrega_migrator;Password=$($taskConfig.POSTGRES_PASSWORD)"
    $taskStart.Environment['ONENTREGA_TEST_CERTIFICATE'] = Join-Path $taskRoot 'work\https\localhost.pfx'
    $taskStart.Environment['ONENTREGA_TEST_CERTIFICATE_PASSWORD'] = Get-Content -LiteralPath 'work\https\password.txt' -Raw
    $taskStart.Environment['ONENTREGA_WEB_PATH'] = Join-Path $taskRoot 'src\web'
    $taskHost = [Diagnostics.Process]::Start($taskStart)
    $taskOutput = $taskHost.StandardOutput.ReadToEndAsync()
    $taskErrors = $taskHost.StandardError.ReadToEndAsync()
    $taskReady = $false
    for ($taskAttempt = 0; $taskAttempt -lt 120; $taskAttempt++) {
        if ($taskHost.HasExited) { throw 'O servidor de testes encerrou antes de ficar disponível.' }
        try {
            $taskHealth = Invoke-RestMethod 'https://localhost:7243/health/live' -TimeoutSec 2
            if ($taskHealth.status -eq 'alive') { $taskReady = $true; break }
        } catch { }
        Start-Sleep -Milliseconds 500
    }
    if (-not $taskReady) { throw 'O servidor temporário não ficou disponível.' }
    $taskCertificate = [Security.Cryptography.X509Certificates.X509Certificate2]::new(
        (Join-Path $taskRoot 'work\https\localhost.pfx'), $taskStart.Environment['ONENTREGA_TEST_CERTIFICATE_PASSWORD'],
        [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
    try {
        # Only the public certificate is trusted by Flutter. No private key or provider key enters the test configuration.
        $taskPublicBytes = $taskCertificate.Export([Security.Cryptography.X509Certificates.X509ContentType]::Cert)
        $taskPem = "-----BEGIN CERTIFICATE-----`n" + [Convert]::ToBase64String($taskPublicBytes, [Base64FormattingOptions]::InsertLineBreaks) + "`n-----END CERTIFICATE-----`n"
    } finally { $taskCertificate.Dispose() }
    $taskDefines = @{
        API_BASE_URL = 'https://localhost:7243'
        TEST_REAL_DELIVERY_FLOW = $true
        DEV_CA_BASE64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($taskPem))
    } | ConvertTo-Json
    $taskDefinesPath = Join-Path $taskRoot 'work\mobile-flow-test.json'
    [IO.File]::WriteAllText($taskDefinesPath, $taskDefines, [Text.UTF8Encoding]::new($false))
    $env:GRADLE_USER_HOME = Join-Path $taskRoot 'work\gradle'
    Push-Location (Join-Path $taskRoot 'src\mobile')
    try {
        & "$PSScriptRoot\flutter.ps1" test test/real_delivery_flow_test.dart "--dart-define-from-file=$taskDefinesPath"
        if ($LASTEXITCODE -ne 0) { throw 'O teste integrado de entrega falhou.' }
    } finally { Pop-Location }
} finally {
    if ($taskHost) {
        try {
            if (-not $taskHost.HasExited) {
                # Graceful shutdown executes fixture.DisposeAsync and removes only its generated database and role.
                $taskHost.StandardInput.WriteLine()
                if (-not $taskHost.WaitForExit(30000)) { throw 'O servidor de testes não encerrou; confira o banco temporário antes de uma nova execução.' }
            }
            if ($taskOutput) { [IO.File]::WriteAllText((Join-Path $taskRoot 'work\mobile-flow-host.log'), $taskOutput.GetAwaiter().GetResult()) }
            if ($taskErrors) { [IO.File]::WriteAllText((Join-Path $taskRoot 'work\mobile-flow-host-error.log'), $taskErrors.GetAwaiter().GetResult()) }
            if ($taskHost.ExitCode -ne 0) { throw 'O servidor temporário terminou com erro. Consulte work/mobile-flow-host-error.log.' }
        } finally { $taskHost.Dispose() }
    }
    $env:GRADLE_USER_HOME = $taskPreviousGradle
    Pop-Location
}
