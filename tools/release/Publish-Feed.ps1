#requires -Version 7.2
param(
    [Parameter(Mandatory)][version]$Version,
    [Parameter(Mandatory)][string]$Notes,
    [ValidateSet('stable','preview')][string]$Channel = 'stable',
    [string]$Package,
    [switch]$Initialize
)
$ErrorActionPreference='Stop'
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
$name = 'GamePilot.Feed.v1'
$keyFile = "$root\src\Core\Updates\publisher.pub"
if ($Initialize -and !(Test-Path $keyFile) -and ![Security.Cryptography.CngKey]::Exists($name)) {
    $key = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256,$name)
    $key.Dispose()
}
$signer = [Security.Cryptography.ECDsaCng]::new([Security.Cryptography.CngKey]::Open($name))
try {
    $public = [Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo())
    if ($Initialize -and !(Test-Path $keyFile)) {
        New-Item -ItemType Directory -Force (Split-Path $keyFile) | Out-Null
        Set-Content $keyFile $public -Encoding ascii
    }
    if ((Get-Content -Raw $keyFile).Trim() -cne $public) {throw 'Unexpected publisher'}
    if ($Version.ToString() -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected three version components' }
    $hash = ''
    $size = 0
    if ($Package) {
        $file = Get-Item -LiteralPath $Package
        if ($file.Name -cne "GamePilot-$Version-win-x64.zip") {throw 'Unexpected filename'}
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        $size = $file.Length
    } elseif (!$Initialize) { throw 'Specify a published zip' }
    $json = [ordered]@{Channel=$Channel; Version="$Version"; Notes=$Notes; Size=$size; Hash=$hash} | ConvertTo-Json -Compress
    $bytes = [Text.Encoding]::UTF8.GetBytes($json)
    $sig = $signer.SignData($bytes,[Security.Cryptography.HashAlgorithmName]::SHA256)
    New-Item -ItemType Directory -Force "$root\updates" | Out-Null
    [ordered]@{Payload=[Convert]::ToBase64String($bytes); Signature=[Convert]::ToBase64String($sig)} |
        ConvertTo-Json | Set-Content "$root\updates\$Channel.json" -Encoding utf8NoBOM
} finally { $signer.Dispose() }
