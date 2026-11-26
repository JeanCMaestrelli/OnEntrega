$ErrorActionPreference = 'Stop'
$taskTlsPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'work\https'
$taskCertificatePath = Join-Path $taskTlsPath 'localhost.pfx'
$taskPasswordPath = Join-Path $taskTlsPath 'password.txt'
if ((Test-Path -LiteralPath $taskCertificatePath) -and (Test-Path -LiteralPath $taskPasswordPath)) { return }
New-Item -ItemType Directory -Path $taskTlsPath -Force | Out-Null
$taskRsa = [Security.Cryptography.RSA]::Create(2048)
try {
    $taskRequest = [Security.Cryptography.X509Certificates.CertificateRequest]::new(
        'CN=localhost', $taskRsa, [Security.Cryptography.HashAlgorithmName]::SHA256,
        [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $taskSan = [Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
    $taskSan.AddDnsName('localhost')
    $taskSan.AddIpAddress([Net.IPAddress]::Loopback)
    $taskSan.AddIpAddress([Net.IPAddress]::IPv6Loopback)
    $taskRequest.CertificateExtensions.Add($taskSan.Build())
    $taskRequest.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($false, $false, 0, $true))
    $taskOids = [Security.Cryptography.OidCollection]::new()
    [void]$taskOids.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.1'))
    $taskRequest.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($taskOids, $true))
    $taskCertificate = $taskRequest.CreateSelfSigned([DateTimeOffset]::UtcNow.AddMinutes(-5), [DateTimeOffset]::UtcNow.AddDays(90))
    try {
        $taskPassword = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
        [IO.File]::WriteAllBytes($taskCertificatePath, $taskCertificate.Export(
            [Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $taskPassword))
        [IO.File]::WriteAllText($taskPasswordPath, $taskPassword)
    } finally { $taskCertificate.Dispose() }
} finally { $taskRsa.Dispose() }
Write-Output 'Certificado HTTPS local gerado em work/https; nenhuma confiança do sistema foi alterada.'
