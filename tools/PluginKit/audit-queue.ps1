#requires -Version 7.4
param(
    [Parameter(Mandatory)][pscredential]$Credential,
    [Parameter(Mandatory)][string]$ReviewKey,
    [ValidateRange(1,20)][int]$Limit=5,
    [string]$Dotnet='dotnet'
)
$ErrorActionPreference='Stop'
$kit=Join-Path $PSScriptRoot 'bin/Release/net8.0-windows/GamePilot.PluginKit.dll'
if(!(Test-Path -LiteralPath $kit)){throw 'Build PluginKit in Release mode first'}
$review=(Resolve-Path -LiteralPath $ReviewKey).Path
. "$PSScriptRoot/../analytics/https.ps1"
try{
    $basic=$Credential.UserName+':'+$Credential.GetNetworkCredential().Password
    $auth='Basic '+[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($basic))
    $basic=$null
    $endpoint='/api/admin/market'
    $queue=(Invoke-LocalApi $endpoint $auth|ConvertFrom-Json).items
    $https.DefaultRequestHeaders.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::Parse($auth)
    $failed=0
    foreach($item in ($queue|Where-Object {$_.status -eq 'pending' -and $_.checks.passed -and !$_.trial}|
        Sort-Object changed|Select-Object -First $Limit)){
        $ticket=[guid]$item.ticket
        $dir=[IO.Directory]::CreateTempSubdirectory('gp-queue-')
        $file=Join-Path $dir.FullName 'sample.gppkg'
        $result=Join-Path $dir.FullName 'receipt.json'
        try{
            $bytes=$https.GetByteArrayAsync("$endpoint/$ticket").GetAwaiter().GetResult()
            if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)) -cne $item.sha){throw 'Package changed'}
            [IO.File]::WriteAllBytes($file,$bytes)
            & $Dotnet $kit audit $file $ticket $item.fingerprint $review $result
            if($LASTEXITCODE){throw 'Audit failed'}
            $receipt=Get-Content -LiteralPath $result -Raw|ConvertFrom-Json
            $null=Invoke-LocalApi "$endpoint/$ticket/audit" $auth POST $receipt 204
            Write-Host "Recorded $ticket"
        }catch{
            $failed++
            Write-Warning "Audit job $ticket did not complete"
        }finally{
            foreach($path in $file,$result){if(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path}}
            $dir.Delete()
        }
    }
    if($failed){throw "Incomplete jobs: $failed"}
}finally{
    $https.Dispose()
    $auth=$null
}
