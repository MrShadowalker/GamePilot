#requires -Version 7.4
# Local framework-dependent output only. No deployment, network configuration or service registration.
param([string]$Dotnet='dotnet')
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$target=Join-Path $root ('artifacts/ecs-'+[guid]::NewGuid().ToString('N'))
& npm --prefix "$root/src/Console" run build
if($LASTEXITCODE){throw 'Console build failed'}
& $Dotnet publish "$root/src/Server" -c Release --no-self-contained -p:UseAppHost=false -p:DebugType=None -p:DebugSymbols=false -o $target -v:q
if($LASTEXITCODE){throw 'Publish failed'}
foreach($file in 'GamePilot.Server.dll','GamePilot.Server.runtimeconfig.json','wwwroot/index.html','Npgsql.dll'){
    if(!(Test-Path -LiteralPath (Join-Path $target $file))){throw "Missing $file"}
}
$unexpected=Get-ChildItem -LiteralPath $target -File -Recurse -Force | Where-Object {
    $_.Name -match '(?i)(^\.env|\.(env|key|pem|pfx|mail|partial|sqlite[0-9]*(-wal|-shm)?|dump|exe|db|p12|pdb)$)' -or
    $_.FullName -match '[/\\](local|docs_private|mail)[/\\]'
}
if($unexpected){throw 'Unexpected local file in staging output'}
Write-Host "PASS portable server bundle $target"
