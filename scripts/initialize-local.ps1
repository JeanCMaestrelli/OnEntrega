$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
Push-Location $taskRoot
try {
    if (-not (Test-Path -LiteralPath '.env')) {
        $taskAdminPassword = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
        $taskAppPassword = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
        @("POSTGRES_PASSWORD=$taskAdminPassword", "ONENTREGA_APP_PASSWORD=$taskAppPassword") |
            Set-Content -LiteralPath '.env' -Encoding utf8
        Write-Output 'Credenciais locais geradas em .env (ignorado pelo Git).'
    }
    docker compose up -d --wait
    if ($LASTEXITCODE -ne 0) { throw 'Não foi possível preparar o PostgreSQL local.' }
} finally { Pop-Location }
