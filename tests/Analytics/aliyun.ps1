#requires -Version 7.4
param([string]$Dotnet='dotnet')
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$folder=New-Item -ItemType Directory -Path "$root/artifacts/aliyun-check-$([guid]::NewGuid().ToString('N'))"
$server="$root/src/Server/bin/Release/net8.0/GamePilot.Server.dll"
& $Dotnet build "$root/src/Server" -c Release -v:q
if($LASTEXITCODE){throw 'Server build failed'}
$spec=[Diagnostics.ProcessStartInfo]::new($Dotnet)
$spec.UseShellExecute=$false
$spec.CreateNoWindow=$true
$spec.RedirectStandardOutput=$true
$spec.RedirectStandardError=$true
$spec.ArgumentList.Add($server)
$spec.ArgumentList.Add('preflight')
foreach($name in @($spec.Environment.Keys)){if($name -match '^(PG|GP_)'){[void]$spec.Environment.Remove($name)}}
function Test-Profile([string]$Name,[string]$Wrong){
    if($Name){$saved=$spec.Environment[$Name];$spec.Environment[$Name]=$Wrong}
    try{
        $p=[Diagnostics.Process]::Start($spec)
        if(!$p.WaitForExit(10000)){throw 'Preflight timed out'}
        if(!$Name){
            if($p.ExitCode -ne 0 -or !$p.StandardOutput.ReadToEnd().Contains('PASS aliyun runtime')){throw 'Offline preflight failed'}
            Write-Host 'PASS simulated ECS, TLS, RDS and mail settings'
        }else{
            if($p.ExitCode -ne 1){throw "Expected configuration rejection for $Name"}
            Write-Host "PASS rejected invalid $Name"
        }
        $p.Dispose()
    }finally{if($Name){$spec.Environment[$Name]=$saved}}
}
$key=[Security.Cryptography.RSA]::Create(2048)
$pfx="$folder/test.pfx"
try{
    $password=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    $req=[Security.Cryptography.X509Certificates.CertificateRequest]::new(
        'CN=portal.example.invalid',$key,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $san=[Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
    $san.AddDnsName('portal.example.invalid')
    $req.CertificateExtensions.Add($san.Build())
    $cert=$req.CreateSelfSigned([datetimeoffset]::UtcNow.AddMinutes(-1),[datetimeoffset]::UtcNow.AddDays(1))
    [IO.File]::WriteAllBytes($pfx,$cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx,$password))
    $req.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($true,$false,0,$true))
    $ca=$req.CreateSelfSigned([datetimeoffset]::UtcNow.AddMinutes(-1),[datetimeoffset]::UtcNow.AddDays(1))
    [IO.File]::WriteAllText("$folder/test.crt",$ca.ExportCertificatePem())
    $config=@{
        GP_PROFILE='aliyun';GP_PUBLIC_HOST='portal.example.invalid';GP_STORAGE='postgres';GP_MAIL_KEY_DIR="$folder/keys"
        GP_PG_CA="$folder/test.crt";GP_PG_HOST='offline-fixture.rds.aliyuncs.com';GP_PG_PORT='5432'
        GP_PG_DATABASE='gp_demo';GP_PG_USER='gp_runtime';GP_PG_PASSWORD=$password;GP_RECOVERY_ID='fixture01'
        GP_TLS_PASSWORD=$password;GP_TLS_PFX=$pfx;GP_SMTP_FROM='demo@example.invalid';GP_SMTP_PASSWORD=$password
    }
    foreach($item in $config.GetEnumerator()){$spec.Environment[$item.Key]=$item.Value}
    Test-Profile
    Test-Profile GP_PG_USER gp_owner
    Test-Profile GP_PG_CA "$folder/missing.crt"
    Test-Profile GP_PG_HOST localhost
    Test-Profile GP_PUBLIC_HOST other.example.invalid
    Test-Profile GP_STORAGE sqlite
    Test-Profile GP_SMTP_PASSWORD ''
    Test-Profile GP_MAIL_KEY_DIR relative
    Test-Profile GP_WECHAT_APP_ID fixture
    Test-Profile GP_RECOVERY_ID 'x'
    Test-Profile GP_MAIL_DIR "$folder/mail"
}finally{
    if($cert){$cert.Dispose()}
    if($ca){$ca.Dispose()}
    $key.Dispose()
    if(Test-Path -LiteralPath $pfx){Remove-Item -LiteralPath $pfx}
}
