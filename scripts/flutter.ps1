$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskLocalFlutter = Join-Path $taskRoot '.tools\flutter\bin\flutter.bat'
$taskFlutterCommand = Get-Command 'flutter.bat' -CommandType Application -ErrorAction SilentlyContinue

if (Test-Path -LiteralPath $taskLocalFlutter) {
    $taskFlutterExecutable = $taskLocalFlutter
} elseif ($taskFlutterCommand) {
    $taskFlutterExecutable = $taskFlutterCommand.Source
} else {
    throw 'Flutter SDK nao encontrado. Instale em .tools\flutter ou adicione flutter\bin ao PATH.'
}

$taskFlutterBin = Split-Path -Parent $taskFlutterExecutable
$env:Path = $taskFlutterBin + [IO.Path]::PathSeparator + $env:Path
$env:PUB_CACHE = Join-Path $taskRoot 'work\pub-cache'
$env:FLUTTER_SUPPRESS_ANALYTICS = 'true'

# Prefer the SDK location configured by the developer, then Android Studio's default.
$taskAndroidSdk = if ($env:ANDROID_HOME) {
    $env:ANDROID_HOME
} elseif ($env:ANDROID_SDK_ROOT) {
    $env:ANDROID_SDK_ROOT
} else {
    Join-Path $env:USERPROFILE 'AppData\Local\Android\Sdk'
}

if (Test-Path -LiteralPath $taskAndroidSdk) {
    $env:ANDROID_HOME = $taskAndroidSdk
    $env:ANDROID_SDK_ROOT = $taskAndroidSdk
}

# Use Android Studio's bundled JDK when JAVA_HOME has not been configured.
$taskStudioJava = Join-Path $env:ProgramFiles 'Android\Android Studio\jbr'
if (-not $env:JAVA_HOME -and (Test-Path -LiteralPath $taskStudioJava)) {
    $env:JAVA_HOME = $taskStudioJava
}

& $taskFlutterExecutable @args
exit $LASTEXITCODE
