#requires -Version 7.4
# Dedicated Windows PostgreSQL 17 cluster only. All directories must be local and trusted.
[CmdletBinding(DefaultParameterSetName='Backup')]
param(
    [Parameter(Mandatory)][string]$PgBin,
    [Parameter(Mandatory)][string]$Base,
    [Parameter(Mandatory)][ValidateRange(1024,65535)][int]$Port,
    [Parameter(Mandatory,ParameterSetName='Restore')][string]$Wal,
    [Parameter(Mandatory,ParameterSetName='Restore')][string]$Destination,
    [Parameter(Mandatory,ParameterSetName='Restore')][datetimeoffset]$Target
)
$ErrorActionPreference='Stop'
$bin=(Resolve-Path -LiteralPath $PgBin).Path
$Base=[IO.Path]::GetFullPath($Base)
if($PSCmdlet.ParameterSetName -eq 'Backup'){
    if((Test-Path -LiteralPath $Base) -or !$env:GP_PHYSICAL_PASSWORD){throw 'Supply new base path and replication credential'}
    $spec=[Diagnostics.ProcessStartInfo]::new("$bin/pg_basebackup.exe")
    $spec.UseShellExecute=$false
    $spec.CreateNoWindow=$true
    foreach($key in @($spec.Environment.Keys)){
        if($key -match '^(PG|GP_)'){[void]$spec.Environment.Remove($key)}
    }
    $spec.Environment['PGPASSWORD']=$env:GP_PHYSICAL_PASSWORD
    foreach($item in '-D',$Base,'-h','127.0.0.1','-p',"$Port",'-U','gp_physical','-w','-X','stream','--checkpoint=fast','--manifest-checksums=SHA256'){
        $spec.ArgumentList.Add($item)
    }
    $proc=[Diagnostics.Process]::Start($spec)
    $proc.WaitForExit()
    if($proc.ExitCode){throw 'Base backup failed'}
    $proc.Dispose()
}
& "$bin/pg_verifybackup.exe" $Base
if($LASTEXITCODE){throw 'Physical backup verification failed'}
if($PSCmdlet.ParameterSetName -eq 'Backup'){return}

$walDir=(Resolve-Path -LiteralPath $Wal).Path
$dest=[IO.Path]::GetFullPath($Destination)
if($walDir -notmatch '^[a-zA-Z]:[\\a-zA-Z0-9_ .-]+$' -or !(Test-Path -LiteralPath $walDir -PathType Container) -or
   (Test-Path -LiteralPath $dest) -or $dest.StartsWith($Base+'\',[StringComparison]::OrdinalIgnoreCase) -or
   $dest.StartsWith($walDir+'\',[StringComparison]::OrdinalIgnoreCase) -or
   (Get-Content -LiteralPath "$Base/PG_VERSION") -ne '17' -or
   (Get-ChildItem -LiteralPath "$Base/pg_tblspc" -Force) -or
   (Get-ChildItem -LiteralPath $Base -Recurse -Attributes ReparsePoint)){
    throw 'Require a new independent destination, simple local WAL path and no external tablespaces'
}
$probe=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,$Port)
try{$probe.Start()}finally{$probe.Stop()}
New-Item -ItemType Directory -Path $dest -ErrorAction Stop | Out-Null
Get-ChildItem -LiteralPath $Base -Force | Copy-Item -Destination $dest -Recurse
$utc=$Target.UtcDateTime.ToString('yyyy-MM-dd HH:mm:ss.ffffff',[Globalization.CultureInfo]::InvariantCulture)+'+00'
# Replace copied settings to avoid inherited data paths, network listeners, logging or archiving.
Set-Content -LiteralPath "$dest/postgresql.auto.conf" -Value '' -Encoding ascii
Set-Content -LiteralPath "$dest/pg_hba.conf" -Value 'host all all 127.0.0.1/32 scram-sha-256' -Encoding ascii
@"
listen_addresses = '127.0.0.1'
port = $Port
archive_mode = off
shared_buffers = 64MB
hot_standby = off
restore_command = 'copy /Y "$($walDir.Replace('\','\\'))\\%f" "%p" >NUL'
recovery_target_time = '$utc'
recovery_target_timeline = 'current'
recovery_target_action = 'promote'
"@ | Set-Content -LiteralPath "$dest/postgresql.conf" -Encoding ascii
New-Item -ItemType File -Path "$dest/recovery.signal" | Out-Null
Write-Host "Recovery prepared for $utc. Start the isolated copy explicitly and verify before use."
