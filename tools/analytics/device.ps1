#requires -Version 7.4
[CmdletBinding(DefaultParameterSetName='List')]
param(
    [Parameter(Mandatory)][pscredential]$Credential,
    [Parameter(Mandatory,ParameterSetName='Enroll')][ValidateLength(1,48)][string]$Label,
    [Parameter(ParameterSetName='Enroll')][ValidateRange(1,90)][int]$Days=30,
    [Parameter(Mandatory,ParameterSetName='Revoke')][guid]$Revoke
)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/https.ps1"
try{
    $auth='Basic '+[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(
        $Credential.UserName+':'+$Credential.GetNetworkCredential().Password))
    $path='/api/me/devices'
    switch($PSCmdlet.ParameterSetName){
        'Enroll' {
            $device=Invoke-LocalApi $path $auth POST @{label=$Label;days=$Days} | ConvertFrom-Json
            $env:GP_INGEST_KEY=$device.token
            $device | Select-Object id,expires
        }
        'Revoke' { $null=Invoke-LocalApi "$path/$Revoke" $auth DELETE $null 204 }
        'List' { Invoke-LocalApi $path $auth | ConvertFrom-Json }
    }
}finally{$https.Dispose()}
