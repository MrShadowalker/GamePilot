#requires -Version 7.4
param([Parameter(Mandatory)][string]$Path)
if(!$env:GP_TLS_PASSWORD){throw 'Set GP_TLS_PASSWORD in this process'}
$key=[Security.Cryptography.RSA]::Create(3072)
try{
    $request=[Security.Cryptography.X509Certificates.CertificateRequest]::new(
        'CN=GamePilot Local',$key,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $san=[Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
    $san.AddIpAddress([Net.IPAddress]::Loopback)
    $request.CertificateExtensions.Add($san.Build())
    $usage=[Security.Cryptography.OidCollection]::new()
    [void]$usage.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.1'))
    $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($usage,$true))
    $cert=$request.CreateSelfSigned([datetimeoffset]::UtcNow.AddMinutes(-2),[datetimeoffset]::UtcNow.AddDays(30))
    $stream=[IO.File]::Open([IO.Path]::GetFullPath($Path),[IO.FileMode]::CreateNew)
    try{$stream.Write($cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx,$env:GP_TLS_PASSWORD))}
    finally{$stream.Dispose()}
    [pscustomobject]@{Sha256=$cert.GetCertHashString([Security.Cryptography.HashAlgorithmName]::SHA256)
        Spki=[Convert]::ToBase64String([Security.Cryptography.SHA256]::HashData($key.ExportSubjectPublicKeyInfo()))}
}finally{
    if($cert){$cert.Dispose()}
    $key.Dispose()
}
