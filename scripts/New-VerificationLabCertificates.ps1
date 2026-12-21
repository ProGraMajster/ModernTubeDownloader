# Ephemeral certificate material for synthetic TLS endpoints. No certificate store writes.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
$dir = (New-Item -ItemType Directory -Path (Join-Path $Root 'local-lab/scratch/tls')).FullName
$now = [DateTimeOffset]::UtcNow
function New-FixtureRequest([string]$Name, $Key) {
    return [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
        "CN=$Name", $Key, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
}
$issuer = [System.Security.Cryptography.RSA]::Create(2048)
try {
    $request = New-FixtureRequest 'MTD-Disposable' $issuer
    $request.CertificateExtensions.Add([System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($true,$false,0,$true))
    $ca = $request.CreateSelfSigned($now.AddMinutes(-5), $now.AddHours(2))
    $ca.ExportCertificatePem() | Set-Content -Encoding ascii "$dir/ca.pem"
    foreach ($name in 'fixture.invalid','wrong.invalid') {
        $key = [System.Security.Cryptography.RSA]::Create(2048)
        try {
            $request = New-FixtureRequest $name $key
            $san = [System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
            $san.AddDnsName($name)
            $request.CertificateExtensions.Add($san.Build())
            $leaf = $request.Create($ca,$now.AddMinutes(-1),$now.AddHours(1),[System.Security.Cryptography.RandomNumberGenerator]::GetBytes(16))
            $leaf.ExportCertificatePem() | Set-Content -Encoding ascii "$dir/$name.pem"
            $key.ExportPkcs8PrivateKeyPem() | Set-Content -Encoding ascii "$dir/$name.key"
            $leaf.Dispose()
        } finally { $key.Dispose() }
    }
    $ca.Dispose()
} finally { $issuer.Dispose() }
