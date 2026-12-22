#requires -Version 7.4
param([Parameter(Mandatory)][string]$PgBin,[string]$Dotnet='dotnet',[switch]$Browser,[switch]$Timed,[switch]$MarketOnly,[switch]$DatabasePackages)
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
$base='/api'
$probe=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,5187)
try{$probe.Start()}finally{$probe.Stop()}
$probe=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
try{$probe.Start();$port=$probe.LocalEndpoint.Port}finally{$probe.Stop()}
function Assert-Result($Value,$Label){
    if(!$Value){throw "Failed: $Label"}
    Write-Host "PASS $Label"
}
function Invoke-DbTool([string[]]$Arguments,[switch]$Fail){
    $env:GP_PG_USER=if($Arguments[0] -in 'backup','schedule'){'gp_backup'}else{'gp_owner'}
    $env:GP_PG_PASSWORD=$roles[$env:GP_PG_USER]
    $message=& $Dotnet $server @Arguments 2>&1
    if(($LASTEXITCODE -ne 0) -ne $Fail.IsPresent){throw "Unexpected exit from $($Arguments[0]): $message"}
    if($Fail){Write-Host "PASS rejected $($Arguments[0])"}else{Write-Host $message}
}
function Read-Sql([string]$Sql){
    $answer=& "$bin/psql.exe" -X -h 127.0.0.1 -p $port -U gp_admin -d $env:GP_PG_DATABASE -v ON_ERROR_STOP=1 -At -c $Sql
    if($LASTEXITCODE){throw 'psql failure'}
    return $answer
}
function Use-Server([scriptblock]$Action){
    if($env:GP_STORAGE -eq 'postgres' -and $provisioned.Add($env:GP_PG_DATABASE)){
        Set-TestAccount create viewer $env:GP_VIEW_KEY viewer
        Set-TestAccount create player $playerPassword player
    }
    $spec=[Diagnostics.ProcessStartInfo]::new($Dotnet,('"{0}" --test-host' -f $server))
    if($env:GP_STORAGE -eq 'postgres'){
        $spec.Environment['GP_PG_USER']='gp_runtime'
        $spec.Environment['GP_PG_PASSWORD']=$roles.gp_runtime
        foreach($name in 'GP_VIEW_KEY','GP_INGEST_KEY','PGPASSWORD'){[void]$spec.Environment.Remove($name)}
    }
    $spec.Environment['GP_MAIL_DIR']=if($mailBlocked){"$work/unavailable"}else{"$work/mail"}
    $spec.Environment['GP_PROFILE']='local'
    $spec.WorkingDirectory=$work.FullName
    $spec.UseShellExecute=$false
    $spec.CreateNoWindow=$true
    $spec.RedirectStandardInput=$true
    $proc=[Diagnostics.Process]::Start($spec)
    try{
        for($i=0;$i -lt 75;$i++){
            if($proc.HasExited){throw 'Server exited before readiness'}
            try{$ready=Invoke-LocalApi "$base/health" | ConvertFrom-Json}catch{Start-Sleep -Milliseconds 100;continue}
            if($ready.storage -ne $env:GP_STORAGE){throw 'Unexpected storage'}
            if($env:GP_STORAGE -eq 'postgres' -and !$devices.ContainsKey($env:GP_PG_DATABASE)){
                $devices[$env:GP_PG_DATABASE]=New-Device $player 'desktop'
            }
            if($env:GP_STORAGE -eq 'postgres'){$env:GP_INGEST_KEY=$devices[$env:GP_PG_DATABASE].token}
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
        $reply=Invoke-LocalApi "$base/v1/$case" $viewer.Authorization
        $tree=[System.Text.Json.Nodes.JsonNode]::Parse([string]$reply)
        if($Record){$baseline[$case]=$tree}
        else{Assert-Result ([System.Text.Json.Nodes.JsonNode]::DeepEquals($tree,$baseline[$case])) $case}
    }
}
$previous=@{}
foreach($key in 'GP_CATALOG_PASSWORD','GP_CATALOG_PIN','GP_CATALOG_KEY','GP_REVIEW_PIN','GP_MARKET_OBJECT_ROOT','GP_TEST_KIT','GP_TEST_RUNTIME','GP_PROFILE','GP_PHYSICAL_PASSWORD','GP_STORAGE','GP_VIEW_KEY','GP_INGEST_KEY','GP_PG_USER','GP_PG_PASSWORD','GP_PG_BIN','GP_PG_PORT','GP_PG_DATABASE','PGPASSWORD','PGHOSTADDR','PGSERVICE','PGOPTIONS'){
    $previous[$key]=[Environment]::GetEnvironmentVariable($key)
}
$started=$false
$stopped=$false
try{
    foreach($key in $previous.Keys){Remove-Item -LiteralPath "Env:$key" -ErrorAction SilentlyContinue}
    . "$PSScriptRoot/credentials.ps1"
    $tlsFolder=$work.FullName
    . "$PSScriptRoot/https.ps1"
    . "$PSScriptRoot/accounts.ps1"
    $provisioned=[Collections.Generic.HashSet[string]]::new()
    $devices=@{}
    $playerPassword=New-TestSecret
    $player=Get-Basic player $playerPassword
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
    $savedKey=$env:GP_VIEW_KEY
    $env:GP_VIEW_KEY=$env:GP_INGEST_KEY
    $null=& $Dotnet $server --test-host 2>&1
    Assert-Result ($LASTEXITCODE -eq 1) 'same credentials rejected'
    $env:GP_VIEW_KEY=$savedKey
    $before=(Get-FileHash $sqlite).Hash
    $env:GP_PG_BIN=$bin
    $env:GP_PG_USER='gp_owner'
    $env:GP_PG_PORT=[string]$port
    $env:GP_PG_PASSWORD=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    $env:PGPASSWORD=$env:GP_PG_PASSWORD
    $env:GP_STORAGE='postgres'
    Set-Content -LiteralPath $passwordFile -Value $env:GP_PG_PASSWORD -Encoding ascii
    & "$bin/initdb.exe" -D $cluster -U gp_admin --locale=C --encoding=UTF8 --auth=scram-sha-256 "--pwfile=$passwordFile" --no-instructions | Out-Null
    if($LASTEXITCODE){throw 'initdb failed'}
    Remove-Item -LiteralPath $passwordFile
    $wal=New-Item -ItemType Directory -Path "$work/wal"
    $walPath=$wal.FullName.Replace('\','/').Replace("'","''")
    Add-Content -LiteralPath "$cluster/postgresql.conf" -Value @"
archive_mode = on
archive_library = 'basic_archive'
basic_archive.archive_directory = '$walPath'
"@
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
    $roles=@{}
    $env:GP_PG_DATABASE='postgres'
    Read-Sql (Get-Content "$root/tools/postgres/roles.sql" -Raw) | Out-Null
    foreach($role in 'gp_owner','gp_runtime','gp_backup','gp_physical'){
        $roles[$role]=New-TestSecret
        "ALTER ROLE $role PASSWORD '$($roles[$role])';" | & "$bin/psql.exe" -X -h 127.0.0.1 -p $port -U gp_admin -d postgres -v ON_ERROR_STOP=1 | Out-Null
        if($LASTEXITCODE){throw 'Role setup failed'}
    }
    foreach($name in 'gp_api','gp_import','gp_recovery','gp_conflict'){
        & "$bin/createdb.exe" -h 127.0.0.1 -p $port -U gp_admin -O gp_owner $name
        if($LASTEXITCODE){throw 'createdb failed'}
    }
    $env:GP_PG_DATABASE='gp_api'
    Invoke-DbTool @('migrate')
    Invoke-DbTool @('migrate')
    Assert-Result ((Read-Sql "SELECT NOT has_table_privilege('gp_runtime','gamepilot.snapshots','DELETE,TRUNCATE') AND NOT has_schema_privilege('gp_runtime','gamepilot','CREATE') AND NOT has_any_column_privilege('gp_backup','gamepilot.snapshots','UPDATE,INSERT') AND NOT has_database_privilege('gp_physical',current_database(),'CONNECT')") -eq 't') 'restricted database roles'
    Assert-Result ((Read-Sql 'SELECT count(*) FROM gamepilot.migrations') -eq 2) 'versioned migrations'
    if($MarketOnly){
        $env:GP_CATALOG_KEY="$work/catalog.pem"
        $env:GP_CATALOG_PASSWORD=New-TestSecret
        $env:GP_CATALOG_PIN=& $Dotnet $server catalog-keygen $env:GP_CATALOG_KEY
        if($LASTEXITCODE){throw "Market signer"}
        $env:GP_MARKET_OBJECT_ROOT=if($DatabasePackages){$null}else{"$work/objects"}
        $env:GP_TEST_KIT="$root/tools/PluginKit/bin/Release/net8.0-windows/GamePilot.PluginKit.dll"
        $env:GP_TEST_RUNTIME=$Dotnet
        & $Dotnet build "$root/tools/PluginKit" -c Release -v:q
        if($LASTEXITCODE){throw 'PluginKit build'}
        $env:GP_REVIEW_PIN=((& $Dotnet $env:GP_TEST_KIT keygen "$work/review.dpapi") -split ' ')[-1]
        & $Dotnet $env:GP_TEST_KIT new library Trail Fixture "$work/source"
        & $Dotnet publish "$work/source" -c Release --no-self-contained -o "$work/sample" -v:q
        if($LASTEXITCODE){throw 'Fixture build'}
        $managerPassword=New-TestSecret
        Set-TestAccount create manager $managerPassword admin
        if($Browser){
            & npm --prefix "$root/src/Console" run build
            if($LASTEXITCODE){throw 'Console build failed'}
            Copy-Item -LiteralPath "$root/src/Server/wwwroot" -Destination $work.FullName -Recurse
        }
        Use-Server {
            $oldAdmin=$env:GP_TEST_ADMIN
            $oldPlayer=$env:GP_TEST_PLAYER
            try{
                $env:GP_TEST_ADMIN=$managerPassword
                $env:GP_TEST_PLAYER=$playerPassword
                & $Dotnet $test --market $work.FullName
                if($LASTEXITCODE){throw 'Distribution checks failed'}
                Read-Sql "UPDATE gp_market.packages SET changed=now()-interval '32 days' WHERE status IN ('published','withdrawn')" | Out-Null
                $credential=[pscredential]::new('manager',(ConvertTo-SecureString $managerPassword -AsPlainText -Force))
                & "$root/tools/PluginKit/audit-queue.ps1" -Credential $credential -ReviewKey "$work/review.dpapi" -Dotnet $Dotnet
                Assert-Result ((Read-Sql "SELECT count(*) FROM gp_market.packages WHERE plugin='Batch' AND receipt IS NOT NULL AND status='pending'") -eq 1) 'batch worker returned report without publishing'
                $header=Get-Basic manager $managerPassword
                $count=(Invoke-LocalApi '/api/admin/market/cleanup' $header POST @{}|ConvertFrom-Json).count
                Assert-Result ($count -eq 1 -and (Read-Sql "SELECT count(*) FROM gp_market.packages WHERE purged IS NOT NULL AND status='published'") -eq '0') 'only retired historical objects removed'
                Assert-Result ((Read-Sql "SELECT NOT has_table_privilege('gp_runtime','gp_market.packages','DELETE') AND NOT has_table_privilege('gp_backup','gp_market.packages','SELECT')") -eq 't') 'market role boundaries'
                if($Browser){
                    & node "$root/src/Console/tests/market.mjs" $work.FullName
                    if($LASTEXITCODE){throw 'Console market checks failed'}
                }
            }finally{
                $env:GP_TEST_ADMIN=$oldAdmin
                $env:GP_TEST_PLAYER=$oldPlayer
            }
        }
        return
    }
    & $Dotnet build "$root/tests/DesktopIdentity" -c Release -v:q
    if($LASTEXITCODE){throw 'Desktop identity build failed'}
    Set-Content "$work/unavailable" 'blocked'
    $mailBlocked=$true
    Use-Server {
        Test-Accounts
        $otherProfilePassword=New-TestSecret
        Set-TestAccount reset second $otherProfilePassword
        $oldOther=$env:GP_TEST_OTHER_PLAYER
        $oldPlayer=$env:GP_TEST_PLAYER
        try {
            $env:GP_TEST_PLAYER=$playerPassword
            $env:GP_TEST_OTHER_PLAYER=$otherProfilePassword
            & $Dotnet "$root/tests/DesktopIdentity/bin/Release/net8.0-windows/DesktopIdentity.dll" "$work/test-vault"
            if($LASTEXITCODE){throw 'Native account test failed'}
        } finally {$env:GP_TEST_PLAYER=$oldPlayer;$env:GP_TEST_OTHER_PLAYER=$oldOther}
        $null=Invoke-LocalApi '/api/auth/email' $null POST @{email='retry@example.invalid';purpose='verify'} 202
        for($i=0;$i -lt 40;$i++){
            $pending=Read-Sql "SELECT count(*) FROM gp_identity.outbox WHERE status='pending' AND attempts>=1 AND payload IS NOT NULL"
            if($pending -eq 1){break}
            Start-Sleep -Milliseconds 150
        }
        Assert-Result ($pending -eq 1) 'outbox retains failed delivery'
        . "$PSScriptRoot/expiry.ps1"
        & $Dotnet $test --test
        if($LASTEXITCODE){throw 'PostgreSQL API failed'}
    }
    $mailBlocked=$false
    Read-Sql @"
        INSERT INTO gp_identity.challenges(email,purpose,digest,issued)
            VALUES ('queue-expired@example.invalid','verify',sha256('expired'::bytea),now()-interval '20 minutes'),
                   ('limit@example.invalid','verify',sha256('limit'::bytea),now());
        INSERT INTO gp_identity.outbox(id,digest,payload,attempts)
            VALUES (gen_random_uuid(),sha256('expired'::bytea),'test',1),
                   (gen_random_uuid(),sha256('limit'::bytea),'test',6);
        INSERT INTO gp_identity.wechat(account,identity_hash) VALUES ('second',sha256('fixture'::bytea));
        UPDATE gp_identity.accounts SET generation=generation+1 WHERE name='second';
"@ | Out-Null
    Assert-Result ((Read-Sql "SELECT count(*) FROM gp_identity.wechat WHERE account='second'") -eq 0) 'account rotation revokes social binding'
    Read-Sql "INSERT INTO gamepilot.snapshots SELECT source,day-31,installation,revision,version,eligible,attempted,succeeded,failed,payload FROM gamepilot.snapshots LIMIT 1" | Out-Null
    Use-Server {
        for($i=0;$i -lt 80;$i++){
            $sent=Read-Sql "SELECT count(*) FROM gp_identity.outbox WHERE status='sent' AND attempts>=2 AND payload IS NULL"
            if($sent -eq 1){break}
            Start-Sleep -Milliseconds 200
        }
        Assert-Result ($sent -eq 1 -and @(Get-ChildItem "$work/mail/*.mail").Count -eq 1) 'mail retry after restart and payload removal'
        Assert-Result ((Read-Sql "SELECT count(DISTINCT status) FROM gp_identity.outbox WHERE status IN ('obsolete','failed') AND payload IS NULL") -eq 2) 'expired and exhausted mail retired'
        Assert-Result ((Read-Sql 'SELECT count(*) FROM gamepilot.snapshots') -eq 4) 'expired snapshot pruned'
        & $Dotnet $test --race
        if($LASTEXITCODE){throw 'Concurrent API failed'}
        Assert-Result ((Read-Sql "SELECT count(*) || '/' || max(revision) FROM gamepilot.snapshots") -eq '5/24') 'unique latest revision'
    }
    Use-Server {
        Assert-Result ((Invoke-LocalApi "$base/v1/lab/overview?days=7" $viewer.Authorization | ConvertFrom-Json).snapshots -eq 5) 'PostgreSQL persistence'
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
    $scheduled="$work/scheduled"
    Invoke-DbTool @('schedule',$scheduled,'1','2','1')
    $oldest=(Get-ChildItem "$scheduled/gp_import/*.dump")[0].FullName
    Copy-Item $archive "$scheduled/gp_import/manual.dump"
    if($Timed){Invoke-DbTool @('schedule',$scheduled,'1','2','2')}
    else{
        Invoke-DbTool @('schedule',$scheduled,'1','2','1')
        Invoke-DbTool @('schedule',$scheduled,'1','2','1')
    }
    Assert-Result (!(Test-Path $oldest) -and (Test-Path "$scheduled/gp_import/manual.dump") -and
        @(Get-ChildItem "$scheduled/gp_import/auto-*.dump.json").Count -eq 2) 'rotation retains two pairs and manual backup'
    $env:GP_PG_USER='gp_runtime'
    $env:GP_PG_PASSWORD=$roles.gp_runtime
    $null=& $Dotnet $server migrate 2>&1
    Assert-Result ($LASTEXITCODE -eq 1) 'runtime cannot migrate'
    $env:GP_PG_USER='gp_backup'
    $env:GP_PG_PASSWORD=$roles.gp_backup
    $null=& $Dotnet $server import-sqlite $sqlite --apply 2>&1
    Assert-Result ($LASTEXITCODE -eq 1) 'backup cannot import'
    Invoke-DbTool @('backup',$archive) -Fail
    Invoke-DbTool @('restore',$archive) -Fail
    $env:GP_PG_DATABASE='gp_recovery'
    Copy-Item $archive "$work/broken.dump"
    Copy-Item "$archive.json" "$work/broken.dump.json"
    Add-Content "$work/broken.dump" 'damaged'
    Invoke-DbTool @('restore',"$work/broken.dump") -Fail
    Assert-Result ((Read-Sql "SELECT count(*) FROM pg_namespace WHERE nspname='gamepilot'") -eq 0) 'checksum checked before restore'
    Invoke-DbTool @('restore',$archive)
    Assert-Result ((Read-Sql 'SELECT count(*) FROM gp_identity.accounts') -eq 0) 'analytics restore excludes credentials'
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
        $managerPassword=New-TestSecret
        Set-TestAccount create manager $managerPassword admin
        Use-Server {
            & $Dotnet $test --demo
            if($LASTEXITCODE){throw 'Demo failed'}
            & node "$root/src/Console/tests/overview.mjs" "$root/artifacts/postgres-preview"
            if($LASTEXITCODE){throw 'Browser check failed'}
            & node "$root/src/Console/tests/auth.mjs" "$work/mail" "$root/artifacts/portal-preview"
            if($LASTEXITCODE){throw 'Sign-in test failed'}
            Assert-Result ((Read-Sql "SELECT count(*) FROM gp_identity.devices WHERE account='roadtrip' AND revoked IS NULL") -eq 0) 'reset revoked issued devices'
            Assert-Result ((Read-Sql "SELECT count(*) FROM gp_identity.sessions WHERE account='roadtrip'") -eq 0) 'logout removed current session'
            $admin=Get-Basic manager $managerPassword
            $path='/api/admin/players'
            $blocked=@{name='player';generation=1;action='disable'}
            foreach($auth in $viewer.Authorization,$player){
                $null=Invoke-LocalApi $path $auth GET $null 403
                $null=Invoke-LocalApi $path $auth POST $blocked 403
            }
            $null=Invoke-LocalApi $path $admin POST @{name='viewer';generation=1;action='disable'} 409
            $oldAdmin=$env:GP_TEST_ADMIN
            $oldPlayer=$env:GP_TEST_PLAYER
            try{
                $env:GP_TEST_ADMIN=$managerPassword
                $env:GP_TEST_PLAYER=$playerPassword
                & node "$root/src/Console/tests/portal.mjs" "$root/artifacts/portal-preview"
                if($LASTEXITCODE){throw 'Portal test failed'}
            }finally{
                $env:GP_TEST_ADMIN=$oldAdmin
                $env:GP_TEST_PLAYER=$oldPlayer
            }
            $null=Invoke-LocalApi $path $admin POST $blocked 409
            Test-Device $devices[$env:GP_PG_DATABASE] 401
            Assert-Result ((Read-Sql 'SELECT count(*) FROM gp_identity.operations') -eq 3) 'three audited actions, stale and unauthorized writes rejected'
        }
    }
    . "$PSScriptRoot/recovery.ps1"
    Write-Host 'PASS PostgreSQL local integration'
}finally{
    if($MarketOnly){
        foreach($name in 'catalog.pem','review.dpapi'){
            $generated=Join-Path $work.FullName $name
            if(Test-Path -LiteralPath $generated){Remove-Item -LiteralPath $generated}
        }
    }
    if(Test-Path -LiteralPath $passwordFile){Remove-Item -LiteralPath $passwordFile}
    if($started){
        & "$bin/pg_ctl.exe" -D $cluster -m fast -w stop
        $stopped=$LASTEXITCODE -eq 0
    }
    foreach($key in $previous.Keys){
        if($null -eq $previous[$key]){Remove-Item -LiteralPath "Env:$key" -ErrorAction SilentlyContinue}
        else{[Environment]::SetEnvironmentVariable($key,$previous[$key])}
    }
    if($https){Close-TestTls}
    if($started -and !$stopped){throw 'Check isolated PostgreSQL shutdown'}
    if($stopped -and $work.Name -match '^pg-check-[a-f0-9]{32}$' -and !(Test-Path "$work/replay/postmaster.pid")){
        foreach($name in 'data','physical','replay','wal','bases'){
            $expected=Join-Path $root "artifacts/$($work.Name)/$name"
            if((Test-Path -LiteralPath $expected) -and (Resolve-Path -LiteralPath $expected).Path -eq $expected){
                Remove-Item -LiteralPath $expected -Recurse -Force
            }
        }
    }
}
