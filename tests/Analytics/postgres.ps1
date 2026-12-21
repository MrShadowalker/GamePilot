#requires -Version 7.4
param([Parameter(Mandatory)][string]$PgBin,[string]$Dotnet='dotnet',[switch]$Browser)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$bin=(Resolve-Path $PgBin).Path
$server="$root/src/Server/bin/Release/net8.0/GamePilot.Server.dll"
$test="$root/tests/Analytics/bin/Release/net8.0/Analytics.dll"
$work=New-Item -ItemType Directory -Path "$root/artifacts/pg-check-$([guid]::NewGuid().ToString('N'))"
$cluster="$work/data"
$archive="$work/check.dump"
$passwordFile="$work/setup.tmp"
$sqlite="$work/local/analytics.sqlite"
$base='http://127.0.0.1:5187/api'
$probe=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,5187)
try{$probe.Start()}finally{$probe.Stop()}
$probe=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
try{$probe.Start();$port=$probe.LocalEndpoint.Port}finally{$probe.Stop()}
function Assert-Result($Value,$Label){
    if(!$Value){throw "Failed: $Label"}
    Write-Host "PASS $Label"
}
function Invoke-DbTool([string[]]$Arguments,[switch]$Fail){
    $message=& $Dotnet $server @Arguments 2>&1
    if(($LASTEXITCODE -ne 0) -ne $Fail.IsPresent){throw "Unexpected exit from $($Arguments[0]): $message"}
    if($Fail){Write-Host "PASS rejected $($Arguments[0])"}else{Write-Host $message}
}
function Read-Sql([string]$Sql){
    $answer=& "$bin/psql.exe" -X -h 127.0.0.1 -p $port -U gp_owner -d $env:GP_PG_DATABASE -v ON_ERROR_STOP=1 -At -c $Sql
    if($LASTEXITCODE){throw 'psql failure'}
    return $answer
}
function Use-Server([scriptblock]$Action){
    $spec=[Diagnostics.ProcessStartInfo]::new($Dotnet,('"{0}" --test-host' -f $server))
    $spec.WorkingDirectory=$work.FullName
    $spec.UseShellExecute=$false
    $spec.CreateNoWindow=$true
    $spec.RedirectStandardInput=$true
    $proc=[Diagnostics.Process]::Start($spec)
    try{
        for($i=0;$i -lt 75;$i++){
            if($proc.HasExited){throw 'Server exited before readiness'}
            try{$ready=Invoke-RestMethod "$base/health" -NoProxy -TimeoutSec 1}catch{Start-Sleep -Milliseconds 100;continue}
            if($ready.storage -ne $env:GP_STORAGE){throw 'Unexpected storage'}
            & $Action
            return
        }
        throw 'Service not ready'
    }finally{
        if(!$proc.HasExited){$proc.StandardInput.Close();if(!$proc.WaitForExit(6000)){throw 'Server did not stop'}}
        $proc.Dispose()
    }
}
$cases='lab/overview?days=7','lab/overview?days=30','demo/overview?days=7','demo/overview?days=30','demo/overview?days=30&version=0.7.4','lab/overview?days=7&version=9.9.9'
$baseline=@{}
function Test-Dashboards([switch]$Record){
    foreach($case in $cases){
        $reply=Invoke-WebRequest "$base/v1/$case" -NoProxy
        $tree=[System.Text.Json.Nodes.JsonNode]::Parse([string]$reply.Content)
        if($Record){$baseline[$case]=$tree}
        else{Assert-Result ([System.Text.Json.Nodes.JsonNode]::DeepEquals($tree,$baseline[$case])) $case}
    }
}
$previous=@{}
foreach($key in 'GP_STORAGE','GP_PG_USER','GP_PG_PASSWORD','GP_PG_BIN','GP_PG_PORT','GP_PG_DATABASE','PGPASSWORD','PGHOSTADDR','PGSERVICE','PGOPTIONS'){
    $previous[$key]=[Environment]::GetEnvironmentVariable($key)
}
$started=$false
$stopped=$false
try{
    foreach($key in $previous.Keys){Remove-Item -LiteralPath "Env:$key" -ErrorAction SilentlyContinue}
    $env:GP_STORAGE='sqlite'
    foreach($project in 'src/Server','tests/Analytics'){
        & $Dotnet build "$root/$project" -c Release -v:q
        if($LASTEXITCODE){throw "Build $project failed"}
    }
    Use-Server {
        & $Dotnet $test --test
        if($LASTEXITCODE){throw 'SQLite API failed'}
        & $Dotnet $test --demo
        if($LASTEXITCODE){throw 'Demo failed'}
        Test-Dashboards -Record
    }
    $before=(Get-FileHash $sqlite).Hash
    $env:GP_PG_BIN=$bin
    $env:GP_PG_USER='gp_owner'
    $env:GP_PG_PORT=[string]$port
    $env:GP_PG_PASSWORD=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    $env:PGPASSWORD=$env:GP_PG_PASSWORD
    $env:GP_STORAGE='postgres'
    Set-Content -LiteralPath $passwordFile -Value $env:GP_PG_PASSWORD -Encoding ascii
    & "$bin/initdb.exe" -D $cluster -U gp_owner --locale=C --encoding=UTF8 --auth=scram-sha-256 "--pwfile=$passwordFile" --no-instructions | Out-Null
    if($LASTEXITCODE){throw 'initdb failed'}
    Remove-Item -LiteralPath $passwordFile
    # Avoid inheriting PowerShell's redirected pipeline in the background server.
    $spec=[Diagnostics.ProcessStartInfo]::new("$bin/pg_ctl.exe")
    $spec.UseShellExecute=$false
    $spec.CreateNoWindow=$true
    foreach($arg in '-D',$cluster,'-l',"$work/postgres.log",'-o',"-h 127.0.0.1 -p $port -c shared_buffers=64MB",'-w','start'){
        $spec.ArgumentList.Add($arg)
    }
    $ctl=[Diagnostics.Process]::Start($spec)
    $started=$true
    if(!$ctl.WaitForExit(70000) -or $ctl.ExitCode){throw 'pg_ctl start failed'}
    $ctl.Dispose()
    foreach($name in 'gp_api','gp_import','gp_recovery','gp_conflict'){
        & "$bin/createdb.exe" -h 127.0.0.1 -p $port -U gp_owner $name
        if($LASTEXITCODE){throw 'createdb failed'}
    }
    $env:GP_PG_DATABASE='gp_api'
    Invoke-DbTool @('migrate')
    Invoke-DbTool @('migrate')
    Assert-Result ((Read-Sql 'SELECT count(*) FROM gamepilot.migrations') -eq 2) 'versioned migrations'
    Use-Server {
        & $Dotnet $test --test
        if($LASTEXITCODE){throw 'PostgreSQL API failed'}
    }
    Read-Sql "INSERT INTO gamepilot.snapshots SELECT source,day-31,installation,revision,version,eligible,attempted,succeeded,failed,payload FROM gamepilot.snapshots LIMIT 1" | Out-Null
    Use-Server {
        Assert-Result ((Read-Sql 'SELECT count(*) FROM gamepilot.snapshots') -eq 4) 'expired snapshot pruned'
        & $Dotnet $test --race
        if($LASTEXITCODE){throw 'Concurrent API failed'}
        Assert-Result ((Read-Sql "SELECT count(*) || '/' || max(revision) FROM gamepilot.snapshots") -eq '5/24') 'unique latest revision'
    }
    Use-Server {
        Assert-Result ((Invoke-RestMethod "$base/v1/lab/overview?days=7" -NoProxy).snapshots -eq 5) 'PostgreSQL persistence'
    }
    $env:GP_PG_DATABASE='gp_import'
    Invoke-DbTool @('migrate')
    Invoke-DbTool @('import-sqlite',$sqlite,'--dry-run')
    Assert-Result ((Read-Sql 'SELECT count(*) FROM gamepilot.snapshots') -eq 0) 'dry run rollback'
    Invoke-DbTool @('import-sqlite',$sqlite,'--apply')
    Invoke-DbTool @('import-sqlite',$sqlite,'--apply')
    Assert-Result ((Get-FileHash $sqlite).Hash -eq $before) 'SQLite source unchanged'
    Use-Server {Test-Dashboards}
    Invoke-DbTool @('backup',$archive)
    Invoke-DbTool @('backup',$archive) -Fail
    Invoke-DbTool @('restore',$archive) -Fail
    $env:GP_PG_DATABASE='gp_recovery'
    Copy-Item $archive "$work/broken.dump"
    Copy-Item "$archive.json" "$work/broken.dump.json"
    Add-Content "$work/broken.dump" 'damaged'
    Invoke-DbTool @('restore',"$work/broken.dump") -Fail
    Assert-Result ((Read-Sql "SELECT count(*) FROM pg_namespace WHERE nspname='gamepilot'") -eq 0) 'checksum checked before restore'
    Invoke-DbTool @('restore',$archive)
    Use-Server {Test-Dashboards}
    $env:GP_PG_DATABASE='gp_import'
    Read-Sql "DELETE FROM gamepilot.snapshots WHERE source='demo'; UPDATE gamepilot.snapshots SET payload='{}' WHERE source='lab'" | Out-Null
    Invoke-DbTool @('import-sqlite',$sqlite,'--apply') -Fail
    Assert-Result ((Read-Sql 'SELECT count(*) FROM gamepilot.snapshots') -eq 4) 'late conflict rolls back whole import'
    Read-Sql "UPDATE gamepilot.migrations SET digest='corrupt' WHERE id=1" | Out-Null
    Invoke-DbTool @('migrate') -Fail
    $env:GP_PG_DATABASE='gp_conflict'
    Invoke-DbTool @('migrate')
    if($Browser){
        & npm --prefix "$root/src/Console" run build
        if($LASTEXITCODE){throw 'Console build failed'}
        Copy-Item -LiteralPath "$root/src/Server/wwwroot" -Destination $work.FullName -Recurse
        Use-Server {
            & $Dotnet $test --demo
            if($LASTEXITCODE){throw 'Demo failed'}
            & node "$root/src/Console/tests/overview.mjs" "$root/artifacts/postgres-preview"
            if($LASTEXITCODE){throw 'Browser check failed'}
        }
    }
    Write-Host 'PASS PostgreSQL local integration'
}finally{
    if(Test-Path -LiteralPath $passwordFile){Remove-Item -LiteralPath $passwordFile}
    if($started){
        & "$bin/pg_ctl.exe" -D $cluster -m fast -w stop
        $stopped=$LASTEXITCODE -eq 0
    }
    foreach($key in $previous.Keys){
        if($null -eq $previous[$key]){Remove-Item -LiteralPath "Env:$key" -ErrorAction SilentlyContinue}
        else{[Environment]::SetEnvironmentVariable($key,$previous[$key])}
    }
    if($started -and !$stopped){throw 'Check isolated PostgreSQL shutdown'}
    if($stopped -and $work.Name -match '^pg-check-[a-f0-9]{32}$' -and
       (Resolve-Path -LiteralPath $cluster).Path -eq (Join-Path $root "artifacts/$($work.Name)/data")){
        Remove-Item -LiteralPath $cluster -Recurse -Force
    }
}
