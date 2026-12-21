#requires -Version 7.4
# Dedicated local PG17 archive only. Keep at least two complete recovery bases.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PgBin,
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory)][ValidateRange(1024,65535)][int]$Port,
    [ValidateRange(2,90)][int]$Keep=3,
    [ValidateRange(1,10080)][int]$Minutes=1440,
    [ValidateRange(0,10000)][int]$Cycles=1,
    [switch]$CheckOnly
)
$ErrorActionPreference='Stop'
$bin=(Resolve-Path -LiteralPath $PgBin).Path
$homeDir=(Resolve-Path -LiteralPath $Root).Path
$bases=Join-Path $homeDir 'bases'
$archive=Join-Path $homeDir 'wal'
function Assert-Directory([string]$Path){
    $dir=Get-Item -LiteralPath $Path -Force
    if(!$dir.PSIsContainer -or $dir.FullName -ne $Path -or ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)){
        throw 'Expected a dedicated local directory without links'
    }
}
function Get-Lsn([string]$Value){
    if($Value -cnotmatch '^([0-9A-F]{1,8})/([0-9A-F]{1,8})$'){throw 'Invalid LSN'}
    return ([Convert]::ToUInt64($Matches[1],16) -shl 32) + [Convert]::ToUInt64($Matches[2],16)
}
function Get-Segment([uint64]$Index){'00000001'+($Index -shr 8).ToString('X8')+($Index -band 255).ToString('X8')}
function Read-Base([string]$Path){
    Assert-Directory $Path
    if((Get-ChildItem -LiteralPath $Path -Recurse -Force -Attributes ReparsePoint) -or
       (Get-Content -LiteralPath "$Path/PG_VERSION") -ne '17'){throw 'Unsupported physical base'}
    & "$bin/pg_verifybackup.exe" -q $Path
    if($LASTEXITCODE){throw 'Base verification failed'}
    $manifest=Get-Content -LiteralPath "$Path/backup_manifest" -Raw | ConvertFrom-Json
    $ranges=$manifest.'WAL-Ranges'
    if($ranges.Count -ne 1 -or $ranges[0].Timeline -ne 1 -or !$manifest.'System-Identifier'){
        throw 'Only one original timeline is supported'
    }
    $start=$ranges[0].'Start-LSN'
    $end=$ranges[0].'End-LSN'
    $first=(Get-Lsn $start) -shr 24
    $last=((Get-Lsn $end)-1) -shr 24
    $label=Get-Content -LiteralPath "$Path/backup_label" -First 1
    if(!$label.Contains("(file $(Get-Segment $first))") -or $last -lt $first){throw 'Unexpected segment layout'}
    [pscustomobject]@{Path=$Path;Cluster=[uint64]$manifest.'System-Identifier';Start=$start;End=$end;First=$first;Last=$last}
}
function Test-Chain($Chain){
    $head=$Chain[0]
    $tail=$Chain[-1]
    for($n=0;$n -lt $Chain.Count;$n++){
        if($Chain[$n].Cluster -ne $head.Cluster -or ($n -and $Chain[$n].First -le $Chain[$n-1].Last)){
            throw 'Mixed cluster or overlapping backup ranges'
        }
    }
    if(Get-ChildItem -LiteralPath $archive -Filter '*.history'){throw 'Multiple timelines require manual review'}
    $final=Join-Path $archive (Get-Segment $tail.Last)
    for($n=0;$n -lt 100 -and !(Test-Path -LiteralPath $final);$n++){Start-Sleep -Milliseconds 150}
    for($i=$head.First;$i -le $tail.Last;$i++){
        $path=Join-Path $archive (Get-Segment $i)
        $item=Get-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
        if(!$item -or $item.Length -ne 16MB -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){
            throw 'WAL missing or invalid. Rotation stopped.'
        }
        # PG17 x64 XLogLongPageHeaderData, timeline 1 and 16 MiB segments.
        $buffer=[byte[]]::new(40)
        $stream=[IO.File]::OpenRead($path)
        try{$stream.ReadExactly($buffer)}finally{$stream.Dispose()}
        if([BitConverter]::ToUInt64($buffer,24) -ne $head.Cluster -or
           [BitConverter]::ToUInt32($buffer,32) -ne 16MB -or
           [BitConverter]::ToUInt32($buffer,4) -ne 1 -or
           [BitConverter]::ToUInt64($buffer,8) -ne ($i -shl 24)){throw 'Unexpected WAL identity'}
    }
    & "$bin/pg_waldump.exe" -q -p $archive -s $head.Start -e $tail.End
    if($LASTEXITCODE){throw 'WAL sequence verification failed'}
}
function Invoke-Rotation {
    $existing=@(Get-ChildItem -LiteralPath $bases -Directory -Force | Where-Object Name -CMatch '^base-[a-f0-9]{32}$')
    $inventory=@(foreach($dir in $existing){Read-Base $dir.FullName})
    if(!$CheckOnly){
        $id=[guid]::NewGuid().ToString('N')
        $pending=Join-Path $bases "pending-$id"
        & "$PSScriptRoot/pitr.ps1" -PgBin $bin -Base $pending -Port $Port
        $new=Read-Base $pending
        $inventory+=$new
    }
    if(!$inventory.Count){throw 'No managed backups'}
    $chain=@($inventory | Sort-Object First)
    Test-Chain $chain
    if($CheckOnly){Write-Host "PASS verified $($chain.Count) physical bases and WAL";return}
    if($chain[-1].Path -ne $pending){throw 'New backup does not advance the chain'}
    $new.Path=Join-Path $bases "base-$id"
    Rename-Item -LiteralPath $pending -NewName "base-$id"
    $expire=$chain.Count-$Keep
    if($expire -le 0){return}
    $boundary=$chain[$expire].First
    for($n=0;$n -lt $expire;$n++){
        $candidate=$chain[$n].Path
        if($candidate -notin $existing.FullName -or (Split-Path $candidate) -ne $bases -or
           (Split-Path $candidate -Leaf) -cnotmatch '^base-[a-f0-9]{32}$'){throw 'Unexpected retirement path'}
        Assert-Directory $candidate
        Remove-Item -LiteralPath $candidate -Recurse -Force
    }
    # Only previously verified segments in the retired range, never pre-existing or future files.
    for($i=$chain[0].First;$i -lt $boundary;$i++){
        $segment=Join-Path $archive (Get-Segment $i)
        Remove-Item -LiteralPath $segment
    }
    Write-Host "Retained $Keep verified bases from $(Get-Segment $boundary)"
}
Assert-Directory $homeDir
Assert-Directory $archive
if(!(Test-Path -LiteralPath $bases)){New-Item -ItemType Directory -Path $bases | Out-Null}
Assert-Directory $bases
$lease=[IO.File]::Open((Join-Path $homeDir 'physical.lock'),'OpenOrCreate','ReadWrite','None')
try{
    for($cycle=1;$Cycles -eq 0 -or $cycle -le $Cycles;$cycle++){
        Invoke-Rotation
        if($CheckOnly -or $cycle -eq $Cycles){break}
        Start-Sleep -Seconds ($Minutes*60)
    }
}finally{$lease.Dispose()}
