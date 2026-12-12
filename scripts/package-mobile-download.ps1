param(
    [string]$ApkPath,
    [string]$BuildToolsPath,
    [string]$SourceCommit
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
if (-not $ApkPath) { $ApkPath = Join-Path $taskRoot 'src/mobile/build/app/outputs/flutter-apk/app-release.apk' }
if (-not $BuildToolsPath) { throw 'Informe -BuildToolsPath com a pasta do Android SDK que contem apksigner.bat e aapt.exe.' }
if ($SourceCommit -notmatch '^[a-f0-9]{40}$') { throw 'Informe -SourceCommit com o SHA Git completo do codigo compilado.' }
$taskVerification = & (Join-Path $BuildToolsPath 'apksigner.bat') verify --verbose --print-certs $ApkPath 2>&1
if ($LASTEXITCODE -ne 0) { throw 'APK sem assinatura valida. Publicacao bloqueada.' }
$taskCertificate = [regex]::Match(($taskVerification -join "`n"), 'Signer #1 certificate SHA-256 digest: ([a-f0-9]{64})').Groups[1].Value
if (-not $taskCertificate) { throw 'Certificado de assinatura nao identificado.' }
$taskBadging = & (Join-Path $BuildToolsPath 'aapt.exe') dump badging $ApkPath
if ($LASTEXITCODE -ne 0) { throw 'Manifesto Android invalido.' }
$taskPackageLine = ($taskBadging | Select-String "^package:").Line
if ($taskPackageLine -notmatch "name='com.onentrega.onentrega_driver'") { throw 'Identificador Android inesperado.' }
$taskVersion = [regex]::Match($taskPackageLine, "versionName='([^']+)'").Groups[1].Value
$taskBuild = [regex]::Match($taskPackageLine, "versionCode='([0-9]+)'").Groups[1].Value
$taskMinSdk = [int]([regex]::Match(($taskBadging -join "`n"), "(?m)^sdkVersion:'([0-9]+)'").Groups[1].Value)
if ($taskVersion -notmatch '^\d+\.\d+\.\d+$' -or -not $taskBuild -or $taskMinSdk -ne 24) {
    throw 'Confira versao/SDK e atualize o template antes de publicar.'
}
$taskApkName = "onentrega-$taskVersion-$taskBuild.apk"
$taskOutput = Join-Path $taskRoot "work/android-release/$taskVersion-$taskBuild"
$taskPublic = Join-Path $taskOutput 'public'
[void](New-Item -ItemType Directory -Path $taskPublic -Force)
$taskHash = (Get-FileHash -LiteralPath $ApkPath -Algorithm SHA256).Hash.ToLowerInvariant()
$taskDestination = Join-Path $taskPublic $taskApkName
if ((Test-Path -LiteralPath $taskDestination) -and (Get-FileHash -LiteralPath $taskDestination -Algorithm SHA256).Hash.ToLowerInvariant() -ne $taskHash) {
    throw 'Esta versao ja foi empacotada com outro hash. Incremente a compilacao antes de publicar.'
}
Copy-Item -LiteralPath $ApkPath -Destination $taskDestination
$taskSize = (Get-Item -LiteralPath $ApkPath).Length
$taskManifest = [ordered]@{
    version=$taskVersion; versionCode=[int]$taskBuild; package='com.onentrega.onentrega_driver'
    api='https://onentrega.com.br'; minSdk=$taskMinSdk; file=$taskApkName
    bytes=$taskSize; sha256=$taskHash; signingCertificateSha256=$taskCertificate; sourceCommit=$SourceCommit
}
[IO.File]::WriteAllText((Join-Path $taskPublic 'release.json'), ($taskManifest | ConvertTo-Json), [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText((Join-Path $taskPublic "$taskApkName.sha256"), "$taskHash  $taskApkName`n", [Text.UTF8Encoding]::new($false))
$taskHtml = [IO.File]::ReadAllText((Join-Path $taskRoot 'deploy/mobile-download/index.template.html'))
$taskHtml = $taskHtml.Replace('@@APK@@',$taskApkName).Replace('@@VERSION@@',$taskVersion).Replace('@@BUILD@@',$taskBuild).Replace('@@MIN_ANDROID@@','7.0').Replace('@@SHA256@@',$taskHash).Replace('@@CERTIFICATE@@',$taskCertificate).Replace('@@SIZE@@',([Math]::Round($taskSize/1000000,1).ToString('0.0',[Globalization.CultureInfo]::InvariantCulture)))
[IO.File]::WriteAllText((Join-Path $taskPublic 'index.html'),$taskHtml,[Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $taskRoot 'deploy/mobile-download/Dockerfile') -Destination $taskOutput
Copy-Item -LiteralPath (Join-Path $taskRoot 'deploy/mobile-download/default.conf') -Destination $taskOutput
$taskArchive = Join-Path (Split-Path -Parent $taskOutput) "onentrega-download-$taskVersion-$taskBuild.tar.gz"
& tar -czf $taskArchive -C $taskOutput Dockerfile default.conf public
if ($LASTEXITCODE -ne 0) { throw 'Falha ao empacotar download.' }
$taskInlineDocker = "FROM nginxinc/nginx-unprivileged:stable-alpine`nUSER root`n"
$taskInlineFiles = @{
    'default.conf' = '/etc/nginx/conf.d/default.conf'
    'public/index.html' = '/usr/share/nginx/html/index.html'
    'public/release.json' = '/usr/share/nginx/html/release.json'
    "public/$taskApkName.sha256" = "/usr/share/nginx/html/$taskApkName.sha256"
}
foreach ($taskFile in $taskInlineFiles.GetEnumerator()) {
    $taskEncoded = [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $taskOutput $taskFile.Key)))
    $taskInlineDocker += "RUN echo '$taskEncoded' | base64 -d > $($taskFile.Value)`n"
}
$taskInlineDocker += "ADD --checksum=sha256:$taskHash https://github.com/JeanCMaestrelli/OnEntrega/releases/download/android-v$taskVersion-$taskBuild/$taskApkName /usr/share/nginx/html/$taskApkName`nRUN chmod 0644 /usr/share/nginx/html/$taskApkName`nUSER 101`nEXPOSE 8080`n"
[IO.File]::WriteAllText((Join-Path $taskOutput 'Dockerfile.inline'),$taskInlineDocker,[Text.UTF8Encoding]::new($false))
Write-Output "Pacote publico: $taskArchive"
Write-Output "Alternativa para a fonte Dockerfile do Easypanel: $taskOutput/Dockerfile.inline (exige APK ja publicado na release GitHub)."
Write-Output "SHA-256: $taskHash"
