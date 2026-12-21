#requires -Version 7.4
param([string]$Dotnet='dotnet')
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$lab=New-Item -ItemType Directory -Path "$root/artifacts/plugin-check-$([Guid]::NewGuid().ToString('N'))"
$kit="$root/tools/PluginKit/bin/Release/net8.0-windows/GamePilot.PluginKit.dll"
$before=$env:GP_TEST_PARENT
$key="$lab/test.dpapi"
& $Dotnet build "$root/tools/PluginKit" -c Release -v:q
if($LASTEXITCODE){throw 'Kit build failed'}
function Invoke-PluginTool([string[]]$Arguments,[switch]$Reject){
    $lines=& $Dotnet $kit @Arguments 2>&1
    if(($LASTEXITCODE -ne 0) -ne $Reject.IsPresent){throw "Unexpected $($Arguments[0]) result $lines"}
    Write-Host "PASS $($Arguments[0]) rejected=$($Reject.IsPresent)"
    return $lines
}
try {
    $identity=Invoke-PluginTool @('keygen',$key)
    $fingerprint=([string]$identity).Split(' ')[-1]
    if($fingerprint -notmatch '^[0-9A-F]{64}$'){throw 'No public fingerprint'}
    $null=Invoke-PluginTool @('keygen',$key) -Reject
    $null=Invoke-PluginTool @('new','library','Rally','Fixture',"$lab/invalid") -Reject
    foreach($kind in 'library','report','session'){
        $id="Example$kind"
        $project="$lab/src/$id"
        $package="$lab/plugins/$id"
        $null=Invoke-PluginTool @('new',$kind,$id,'Fixture',$project)
        # Verify the actual worker token and job from inside all three templates.
        $code=Get-Content -LiteralPath "$project/Program.cs" -Raw
        $probe=@'
[System.Runtime.InteropServices.DllImport("advapi32.dll")]
static extern bool GetTokenInformation(nint token,int kind,out int value,int length,out int returned);
[System.Runtime.InteropServices.DllImport("kernel32.dll")]
static extern bool IsProcessInJob(nint process,nint job,out bool member);
if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
using var identity=System.Security.Principal.WindowsIdentity.GetCurrent();
if(!GetTokenInformation(identity.Token,29,out int container,4,out _)||container!=1 ||
   !IsProcessInJob(-1,0,out bool member)||!member ||
   Environment.GetEnvironmentVariable("GP_TEST_PARENT")!=null)
    throw new InvalidOperationException("Isolation missing");
'@
        $code=$code.Insert($code.IndexOf('return '),$probe+[Environment]::NewLine)
        Set-Content -LiteralPath "$project/Program.cs" -Value $code -Encoding utf8NoBOM
        $env:GP_TEST_PARENT='test'
        & $Dotnet publish $project -c Release -o $package --no-self-contained -v:q
        if($LASTEXITCODE){throw "Template failed $kind"}
        $null=Invoke-PluginTool @('check',$package)
        $null=Invoke-PluginTool @('verify',$package) -Reject
        $null=Invoke-PluginTool @('sign',$package,$key)
        $info=Invoke-PluginTool @('verify',$package)
        if($info -notcontains "Publisher SHA-256 $fingerprint"){throw 'Wrong publisher'}
        $archive="$lab/$id.gppkg"
        $null=Invoke-PluginTool @('pack',$package,$archive)
        $inspection=Invoke-PluginTool @('inspect',$archive)
        if($inspection -notcontains "Publisher SHA-256 $fingerprint"){throw 'Archive publisher mismatch'}
        $null=Invoke-PluginTool @('debug',$package,'other') -Reject
        $run=Invoke-PluginTool @('debug',$package,$fingerprint)
        if(($run[-1] | ConvertFrom-Json).Metrics.Count -ne 1){throw 'Invalid sample result'}
        Add-Content -LiteralPath "$package/plugin.json" -Value ' '
        $null=Invoke-PluginTool @('verify',$package) -Reject
        $null=Invoke-PluginTool @('sign',$package,$key)
        $null=Invoke-PluginTool @('verify',$package)
        Set-Content -LiteralPath "$package/extra.txt" -Value 'new file'
        $null=Invoke-PluginTool @('verify',$package) -Reject
    }
    Write-Host 'PASS all three templates'
    $source="$lab/src/Examplelibrary"
    $broken="$lab/upgrade/Examplelibrary"
    $manifest=Get-Content -LiteralPath "$source/plugin.json" -Raw | ConvertFrom-Json
    $manifest.PluginVersion='1.1.0'
    $manifest | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath "$source/plugin.json" -Encoding utf8NoBOM
    Set-Content -LiteralPath "$source/Program.cs" -Value 'return 1;'
    & $Dotnet publish $source -c Release -o $broken --no-self-contained -v:q
    if($LASTEXITCODE){throw 'Failed to build upgrade fixture'}
    $null=Invoke-PluginTool @('sign',$broken,$key)
    $null=Invoke-PluginTool @('pack',$broken,"$lab/BrokenUpgrade.gppkg")
    & $Dotnet run --project "$root/tests/Checks" -c Release -- --package-smoke $lab.FullName $fingerprint
    if($LASTEXITCODE){throw 'First response recovery failed'}
}finally{
    $env:GP_TEST_PARENT=$before
    if(Test-Path -LiteralPath $key){Remove-Item -LiteralPath $key}
}
