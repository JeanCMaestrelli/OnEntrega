$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
Push-Location (Join-Path $taskRoot 'src\web')
try {
    & "$PSScriptRoot\initialize-local-https.ps1"
    npm run dev
    if ($LASTEXITCODE -ne 0) { throw 'Não foi possível iniciar a central web.' }
} finally { Pop-Location }
