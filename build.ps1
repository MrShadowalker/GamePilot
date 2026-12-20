param([switch]$Preview)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT=1
$env:DOTNET_CLI_HOME="$PSScriptRoot\.tools"
$env:DOTNET_NOLOGO=1
$dot="$PSScriptRoot\.tools\dotnet\dotnet.exe"
if(!(Test-Path $dot)){$dot=(Get-Command dotnet.exe).Source}
$version=([xml](Get-Content "$PSScriptRoot\Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$out="$PSScriptRoot\artifacts\releases\GamePilot-$version"
foreach($name in 'Desktop','Rally','Storage','Session','Break','Calendar'){
 $target=if($name -eq 'Desktop'){$out}elseif($name -in "Break","Calendar"){"$out\catalog\$name"}else{"$out\plugins\$name"}
 $project=if($name -eq "Desktop"){"src\Desktop"}else{"src\Plugins\$name"}
 & $dot publish $project -c Release -o $target --no-self-contained -v:q
 if($LASTEXITCODE){throw "Build failed: $name"}
}
& $dot publish src/Launcher -c Release -o "$out\launcher" --no-self-contained -v:q
if($LASTEXITCODE){throw "Launcher build failed"}
Copy-Item -LiteralPath "$PSScriptRoot\LICENSE","$PSScriptRoot\README.md" -Destination $out
New-Item -ItemType Directory -Force "$out\docs" | Out-Null
Copy-Item -Path "$PSScriptRoot\docs\*.md" -Destination "$out\docs"
New-Item -ItemType Directory -Force "$out\docs\decisions" | Out-Null
Copy-Item -Path "$PSScriptRoot\docs\decisions\*.md" -Destination "$out\docs\decisions"
if($Preview){
 $p=Start-Process "$out\GamePilot.exe" -ArgumentList '--preview',('"{0}\artifacts\previews\{1}"' -f $PSScriptRoot,$version) -WindowStyle Hidden -Wait -PassThru
 if($p.ExitCode){throw "Preview failed: $($p.ExitCode)"}
}
