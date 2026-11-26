$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskTlsPath = Join-Path $taskRoot 'work\https'
& "$PSScriptRoot\initialize-local-https.ps1"
$taskSecret = Get-Content -LiteralPath (Join-Path $taskTlsPath 'password.txt') -Raw
$taskCertificate = [Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadPkcs12FromFile(
    (Join-Path $taskTlsPath 'localhost.pfx'), $taskSecret,
    [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
try {
    if ($taskCertificate.Subject -ne 'CN=localhost' -or $taskCertificate.Issuer -ne 'CN=localhost' -or
        $taskCertificate.NotBefore -gt (Get-Date) -or $taskCertificate.NotAfter -lt (Get-Date)) {
        throw 'O certificado local está inválido ou expirado. Gere um novo certificado de desenvolvimento.'
    }
    $taskTrustedPath = "Cert:\CurrentUser\Root\$($taskCertificate.Thumbprint)"
    if (-not (Test-Path -LiteralPath $taskTrustedPath)) {
        $taskPublicPath = Join-Path $taskTlsPath 'localhost.cer'
        [IO.File]::WriteAllBytes($taskPublicPath, $taskCertificate.Export(
            [Security.Cryptography.X509Certificates.X509ContentType]::Cert))
        Import-Certificate -FilePath $taskPublicPath -CertStoreLocation Cert:\CurrentUser\Root | Out-Null
    }
    Write-Output "Certificado localhost confiável para o usuário atual: $($taskCertificate.Thumbprint)"
} finally {
    $taskCertificate.Dispose()
    $taskSecret = $null
}
