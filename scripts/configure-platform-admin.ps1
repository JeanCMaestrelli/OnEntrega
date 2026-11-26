[CmdletBinding(DefaultParameterSetName = 'Configure')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Configure')]
    [string]$Email,
    [Parameter(ParameterSetName = 'Configure')]
    [switch]$GeneratePassword,
    [Parameter(Mandatory, ParameterSetName = 'Show')]
    [switch]$Show
)
$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { throw 'Este armazenamento local usa a proteção do usuário Windows. Em outros ambientes, configure Bootstrap__Email e Bootstrap__Password por variáveis de ambiente.' }
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskPath = Join-Path $taskRoot 'work\platform-admin.credential.xml'
if ($Show) {
    if (-not (Test-Path -LiteralPath $taskPath)) { throw 'O acesso inicial ainda não foi configurado neste ambiente.' }
    $taskCredential = Import-Clixml -LiteralPath $taskPath
    Write-Output "E-mail: $($taskCredential.UserName)"
    Write-Output "Senha inicial: $($taskCredential.GetNetworkCredential().Password)"
    return
}
$Email = $Email.Trim()
Add-Type -AssemblyName System.ComponentModel.DataAnnotations
if ($Email.Length -gt 256 -or -not [ComponentModel.DataAnnotations.EmailAddressAttribute]::new().IsValid($Email)) {
    throw 'Informe um e-mail válido.'
}
if (Test-Path -LiteralPath $taskPath) {
    throw 'A configuração inicial já existe. Use -Show para consultar. Este comando não redefine a senha de uma conta existente.'
}
if ($GeneratePassword) {
    $taskBytes = New-Object byte[] 24
    $taskRandom = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $taskRandom.GetBytes($taskBytes) }
    finally { $taskRandom.Dispose() }
    $taskRandomPassword = 'Aa1!' + [BitConverter]::ToString($taskBytes).Replace('-', '')
    $taskSecret = ConvertTo-SecureString -String $taskRandomPassword -AsPlainText -Force
    $taskRandomPassword = $null
} else {
    $taskSecret = Read-Host 'Senha inicial (12 a 128 caracteres, com maiúscula, minúscula, número e símbolo)' -AsSecureString
}
$taskCredential = [PSCredential]::new($Email, $taskSecret)
try {
    $taskPassword = $taskCredential.GetNetworkCredential().Password
    if ($taskPassword.Length -lt 12 -or $taskPassword.Length -gt 128 -or
        $taskPassword -cnotmatch '[A-Z]' -or $taskPassword -cnotmatch '[a-z]' -or
        $taskPassword -notmatch '[0-9]' -or $taskPassword -notmatch '[^a-zA-Z0-9]') {
        throw 'A senha deve ter entre 12 e 128 caracteres, com maiúscula, minúscula, número e símbolo.'
    }
    New-Item -ItemType Directory -Path (Split-Path -Parent $taskPath) -Force | Out-Null
    $taskCredential | Export-Clixml -LiteralPath $taskPath
    Write-Output 'Acesso inicial configurado, com senha criptografada para o usuário Windows atual em work/. A API criará o administrador na próxima inicialização.'
} finally {
    $taskPassword = $null
    $taskCredential = $null
    $taskSecret.Dispose()
}
