param([string]$Dotnet='dotnet',[switch]$Browser)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
foreach($project in 'src/Server','tests/Analytics'){
    & $Dotnet build "$root/$project" -c Release -v:q
    if($LASTEXITCODE){throw "Failed to build $project"}
}
$folder=New-Item -ItemType Directory -Path "$root/artifacts/analytics-$([guid]::NewGuid().ToString('N'))" -Force
if($Browser){
    & npm --prefix "$root/src/Console" run build
    if($LASTEXITCODE){throw 'Console build failed'}
    Copy-Item -LiteralPath "$root/src/Server/wwwroot" -Destination $folder.FullName -Recurse
}
$server="$root/src/Server/bin/Release/net8.0/GamePilot.Server.dll"
$test="$root/tests/Analytics/bin/Release/net8.0/Analytics.dll"
function Start-LocalTestHost {
    $spec=[Diagnostics.ProcessStartInfo]::new($Dotnet,('"{0}" --test-host' -f $server))
    $spec.WorkingDirectory=$folder.FullName
    $spec.Environment['GP_STORAGE']='sqlite'
    $spec.Environment['GP_PROFILE']='local'
    $spec.Environment['GP_MAIL_DIR']="$folder/mail"
    $spec.UseShellExecute=$false
    $spec.CreateNoWindow=$true
    $spec.RedirectStandardInput=$true
    $proc=[Diagnostics.Process]::Start($spec)
    for($i=0;$i -lt 60;$i++){
        if($proc.HasExited){throw 'Test host failed. Check port 5187.'}
        try{
            $health=Invoke-LocalApi '/api/health' | ConvertFrom-Json
            if($health.service -eq 'GamePilot.Server' -and $health.storage -eq 'sqlite' -and !$proc.HasExited){return $proc}
        }catch{}
        Start-Sleep -Milliseconds 100
    }
    $proc.StandardInput.Close()
    throw 'No test service'
}
$probe=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,5187)
try{$probe.Start()}finally{$probe.Stop()}
$oldView=$env:GP_VIEW_KEY
$oldIngest=$env:GP_INGEST_KEY
try{
    . "$PSScriptRoot/credentials.ps1"
    $tlsFolder=$folder.FullName
    . "$PSScriptRoot/https.ps1"
$hostProcess=Start-LocalTestHost
try{
    if($Browser){
        & $Dotnet $test --demo
        if($LASTEXITCODE){throw 'Demo failed'}
        & node "$root/src/Console/tests/overview.mjs" "$root/artifacts/analytics-preview"
        if($LASTEXITCODE){throw 'Browser test failed'}
        return
    }
    & $Dotnet $test --test
    if($LASTEXITCODE){throw 'Analytics integration failed'}
}finally{
    $hostProcess.StandardInput.Close()
    if(!$hostProcess.WaitForExit(5000)){throw 'Test host did not exit'}
}
$hostProcess=Start-LocalTestHost
try{
    $report=Invoke-LocalApi '/api/v1/lab/overview?days=7' $viewer.Authorization | ConvertFrom-Json
    if($report.snapshots -ne 4){throw 'Persistence check failed'}
    Write-Output 'PASS persisted across restart'
}finally{
    $hostProcess.StandardInput.Close()
    if(!$hostProcess.WaitForExit(5000)){throw 'Test host did not exit'}
}
}finally{
    if($https){Close-TestTls}
    $env:GP_VIEW_KEY=$oldView
    $env:GP_INGEST_KEY=$oldIngest
}
