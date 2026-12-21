function Set-TestAccount($Action,$Name,$Password,$Kind){
    $env:GP_PG_USER='gp_owner'
    $env:GP_PG_PASSWORD=$roles.gp_owner
    $params=@('account',$Action,$Name)
    if($Kind){$params+=$Kind}
    $Password | & $Dotnet $server @params | Out-Null
    if($LASTEXITCODE){throw "Account $Action failed"}
}
function Get-Basic($Name,$Password){
    'Basic '+[Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes($Name+':'+$Password))
}
function New-Device($Auth,$Label){
    Invoke-LocalApi '/api/me/devices' $Auth POST @{label=$Label;days=7} | ConvertFrom-Json
}
function Test-Device($Device,$Expected){
    # A malformed body reaches validation only when the device was accepted.
    $null=Invoke-LocalApi '/api/v1/lab/days' ('Bearer '+$Device.token) POST @{schema=0} $Expected
}
function Test-Accounts {
    $path='/api/me/devices'
    Assert-Result ((Read-Sql "SELECT NOT has_table_privilege('gp_backup','gp_identity.accounts','SELECT') AND NOT has_any_column_privilege('gp_runtime','gp_identity.devices','UPDATE')") -eq 't') 'restricted identity tables'
    $other=New-TestSecret
    Set-TestAccount create second $other player
    $second=Get-Basic second $other
    $null=Invoke-LocalApi '/api/me' (Get-Basic player (New-TestSecret)) GET $null 401
    $null=Invoke-LocalApi '/api/v1/demo/overview?days=7' $player GET $null 403
    $null=Invoke-LocalApi $path $viewer.Authorization POST @{label='test';days=1} 403
    $null=Invoke-LocalApi $path $player POST @{label='bad';days=91} 400
    $device=New-Device $player '家庭电脑'
    $otherDevice=New-Device $second 'laptop'
    $tool="$root/tools/analytics/device.ps1"
    $previousToken=$env:GP_INGEST_KEY
    $credential=[pscredential]::new('second',(ConvertTo-SecureString $other -AsPlainText -Force))
    try{
        $issued=& $tool -Credential $credential -Label 'desktop-cli' -Days 3
        $cliDevice=@{token=$env:GP_INGEST_KEY}
        Test-Device $cliDevice 400
        $entries=& $tool -Credential $credential
        Assert-Result ($issued.id -in $entries.id -and !$issued.token) 'device CLI list and enrollment'
        & $tool -Credential $credential -Revoke $issued.id
        Test-Device $cliDevice 401
    }finally{$env:GP_INGEST_KEY=$previousToken}
    Test-Device $device 400
    $list=Invoke-LocalApi $path $player
    Assert-Result ($list.Contains($device.id) -and !$list.Contains($otherDevice.id) -and !$list.Contains($device.token)) 'device isolation and one-time token'
    $null=Invoke-LocalApi "$path/$($device.id)" $second DELETE $null 404
    $null=Invoke-LocalApi "$path/$($device.id)" $player DELETE $null 204
    Test-Device $device 401
    Test-Device $otherDevice 400
    $expired=New-Device $second 'expired'
    Read-Sql "UPDATE gp_identity.devices SET expires=now()-interval '1 minute' WHERE id='$($expired.id)'" | Out-Null
    Test-Device $expired 401
    Set-TestAccount disable second
    Test-Device $otherDevice 401
    $null=Invoke-LocalApi '/api/me' $second GET $null 401
    Set-TestAccount enable second
    Test-Device $otherDevice 401
    $reset=New-Device $second 'replace'
    $newPassword=New-TestSecret
    Set-TestAccount reset second $newPassword
    Test-Device $reset 401
    $null=Invoke-LocalApi '/api/me' $second GET $null 401
    $null=Invoke-LocalApi '/api/me' (Get-Basic second $newPassword)
    Write-Host 'PASS user roles, device revocation, expiration, disable, enable and password reset'
    $wrong=[GamePilotLocalClient]::Create((New-TestSecret))
    try{
        $accepted=$false
        try{$null=$wrong.GetAsync('/api/health').GetAwaiter().GetResult();$accepted=$true}catch [Net.Http.HttpRequestException]{}
        Assert-Result (!$accepted) 'wrong certificate rejected'
    }finally{$wrong.Dispose()}
}
