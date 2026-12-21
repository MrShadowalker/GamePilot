param([switch]$Preview,[switch]$Development)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT=1
$env:DOTNET_CLI_HOME="$PSScriptRoot\.tools"
$env:DOTNET_NOLOGO=1
$dot="$PSScriptRoot\.tools\dotnet\dotnet.exe"
if(!(Test-Path $dot)){$dot=(Get-Command dotnet.exe).Source}
$version=([xml](Get-Content "$PSScriptRoot\Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$out="$PSScriptRoot\artifacts\releases\GamePilot-$version"
$stage=Join-Path $PSScriptRoot ("artifacts/plugin-build/"+[guid]::NewGuid().ToString("N"))
if($Development){$out=Join-Path $stage "GamePilot-$version"}
foreach($name in 'Rally','Storage','Session','Break','Calendar'){
 $target=if($name -in "Break","Calendar"){"$stage\catalog\$name"}else{"$stage\plugins\$name"}
 $project="src\Plugins\$name"
 & $dot publish $project -c Release -o $target --no-self-contained -v:q
 if($LASTEXITCODE){throw "Build failed: $name"}
}
$index=Join-Path $stage 'builtins.json'
& $dot run --project tools/PluginKit -c Release -- index $stage $index
if($LASTEXITCODE){throw "Plugin validation failed"}
& $dot publish src/Desktop -c Release -o $out --no-self-contained "-p:PluginIndex=$index" -v:q
if($LASTEXITCODE){throw "Desktop build failed"}
foreach($kind in 'catalog','plugins'){
 New-Item -ItemType Directory -Force "$out/$kind" | Out-Null
 Copy-Item -Path "$stage/$kind/*" -Destination "$out/$kind" -Recurse -Force
}
$actual=Join-Path $stage 'installed.json'
& $dot run --project tools/PluginKit -c Release --no-build -- index $out $actual
if($LASTEXITCODE -or (Get-FileHash $index).Hash -ne (Get-FileHash $actual).Hash){throw "Unexpected files in output. Build into a clean directory."}
if($Development){Write-Host "Development output: $out"}
& $dot publish src/Launcher -c Release -o "$out\launcher" --no-self-contained -v:q
if($LASTEXITCODE){throw "Launcher build failed"}
Copy-Item -LiteralPath "$PSScriptRoot\LICENSE","$PSScriptRoot\README.md" -Destination $out
New-Item -ItemType Directory -Force "$out\docs" | Out-Null
Copy-Item -Path "$PSScriptRoot\docs\*.md" -Destination "$out\docs"
New-Item -ItemType Directory -Force "$out\docs\decisions" | Out-Null
Copy-Item -Path "$PSScriptRoot\docs\decisions\*.md" -Destination "$out\docs\decisions"
if($Preview){
 $shots=if($Development){"$stage/previews"}else{"$PSScriptRoot/artifacts/previews/$version"}
 $p=Start-Process "$out\GamePilot.exe" -ArgumentList '--preview',('"{0}"' -f $shots) -WindowStyle Hidden -Wait -PassThru
 if($p.ExitCode){throw "Preview failed: $($p.ExitCode)"}
}
