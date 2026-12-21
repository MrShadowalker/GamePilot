# Runs only in postgres.ps1's synthetic cluster.
$env:GP_PG_DATABASE='gp_api'
$env:GP_PHYSICAL_PASSWORD=$roles.gp_physical
$pitr="$root/tools/postgres/pitr.ps1"
$physical="$work/physical"
$copy="$work/replay"
& $pitr -PgBin $bin -Base $physical -Port $port
Remove-Item Env:GP_PHYSICAL_PASSWORD
Read-Sql 'UPDATE gamepilot.snapshots SET revision=25 WHERE revision=24' | Out-Null
$target=[datetimeoffset]::Parse((Read-Sql 'SELECT clock_timestamp()'))
Start-Sleep -Milliseconds 150
Read-Sql 'DELETE FROM gamepilot.snapshots' | Out-Null
$segment=Read-Sql 'SELECT pg_walfile_name(pg_current_wal_lsn())'
Read-Sql 'SELECT pg_switch_wal()' | Out-Null
for($i=0;$i -lt 100 -and !(Test-Path "$wal/$segment");$i++){Start-Sleep -Milliseconds 150}
Assert-Result (Test-Path "$wal/$segment") 'post-backup WAL archived'
$probe=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
try{$probe.Start();$other=$probe.LocalEndpoint.Port}finally{$probe.Stop()}
& $pitr -PgBin $bin -Base $physical -Port $other -Wal $wal -Destination $copy -Target $target
$replay=[Diagnostics.ProcessStartInfo]::new("$bin/pg_ctl.exe")
$replay.UseShellExecute=$false
$replay.CreateNoWindow=$true
foreach($item in '-D',$copy,'-l',"$work/replay.log",'-w','start'){$replay.ArgumentList.Add($item)}
try{
    $ctl=[Diagnostics.Process]::Start($replay)
    if(!$ctl.WaitForExit(70000) -or $ctl.ExitCode){throw 'Replay failed, see replay.log'}
    $ctl.Dispose()
    # pg_ctl can report startup during the last recovery checkpoint.
    for($i=0;$i -lt 80;$i++){
        & "$bin/pg_isready.exe" -q -h 127.0.0.1 -p $other -U gp_admin -d gp_api
        if(!$LASTEXITCODE){break}
        Start-Sleep -Milliseconds 200
    }
    if($LASTEXITCODE){throw 'Recovery did not reach readiness'}
    $result=& "$bin/psql.exe" -X -h 127.0.0.1 -p $other -U gp_admin -d gp_api -At -c "SELECT count(*) || '/' || max(revision) || '/' || pg_is_in_recovery() FROM gamepilot.snapshots"
    Assert-Result ($result -eq '5/25/false') 'PITR includes post-base update and excludes later deletion'
    Assert-Result ((Read-Sql 'SELECT count(*) FROM gamepilot.snapshots') -eq 0) 'source unchanged after isolated recovery'
}finally{
    if(Test-Path -LiteralPath "$copy/postmaster.pid"){
        & "$bin/pg_ctl.exe" -D $copy -m fast -w stop
        if($LASTEXITCODE){throw 'Check isolated recovery shutdown'}
    }
}
