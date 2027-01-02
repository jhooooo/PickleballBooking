[CmdletBinding()]
param(
    [string]$Issuer,
    [string]$Resource,
    [int]$ValidityYears = 2
)

$ErrorActionPreference = "Stop"

if ($ValidityYears -lt 1) {
    throw "ValidityYears must be at least 1."
}

function New-RsaCertificate {
    param(
        [Parameter(Mandatory)]
        [string]$Subject,

        [Parameter(Mandatory)]
        [string]$Purpose,

        [Parameter(Mandatory)]
        [int]$ValidityYears
    )

    $rsa = [System.Security.Cryptography.RSA]::Create(3072)
    $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
        $Subject,
        $rsa,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)

    $keyUsage = [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature
    if ($Purpose -eq "Encryption") {
        $keyUsage = [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::KeyEncipherment
    }

    $request.CertificateExtensions.Add(
        [System.Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new(
            $keyUsage,
            $false))

    $notBefore = [DateTime]::UtcNow.AddMinutes(-5)
    $notAfter = [DateTime]::UtcNow.AddYears($ValidityYears)
    $certificate = $request.CreateSelfSigned($notBefore, $notAfter)

    $thumbprint = $certificate.Thumbprint.ToUpperInvariant()
    $pfx = $certificate.Export(
        [System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx)
    $base64 = [Convert]::ToBase64String($pfx)

    $certificate.Dispose()
    $rsa.Dispose()

    return [PSCustomObject]@{
        Thumbprint = $thumbprint
        Base64 = $base64
    }
}

$signing = New-RsaCertificate `
    -Subject "CN=Pickleball Booking MCP OAuth Signing" `
    -Purpose "Signing" `
    -ValidityYears $ValidityYears
$encryption = New-RsaCertificate `
    -Subject "CN=Pickleball Booking MCP OAuth Encryption" `
    -Purpose "Encryption" `
    -ValidityYears $ValidityYears

$env:McpOAuth__SigningCertificateThumbprints = $signing.Thumbprint
$env:McpOAuth__EncryptionCertificateThumbprints = $encryption.Thumbprint
$signingEnvironmentName = "McpOAuth__Certificates__$($signing.Thumbprint)"
$encryptionEnvironmentName = "McpOAuth__Certificates__$($encryption.Thumbprint)"
[Environment]::SetEnvironmentVariable($signingEnvironmentName, $signing.Base64, "Process")
[Environment]::SetEnvironmentVariable($encryptionEnvironmentName, $encryption.Base64, "Process")

if (-not [string]::IsNullOrWhiteSpace($Issuer)) {
    $env:McpOAuth__Issuer = $Issuer
}
if (-not [string]::IsNullOrWhiteSpace($Resource)) {
    $env:McpOAuth__Resource = $Resource
}

Write-Host "Set MCP OAuth certificate environment variables for the current PowerShell session."
Write-Host "Signing thumbprint: $($signing.Thumbprint)"
Write-Host "Encryption thumbprint: $($encryption.Thumbprint)"
Write-Host "Certificate PFX Base64 values and private keys were kept in memory and were not written to disk."
