$tlsOld=@{}
foreach($key in 'GP_TLS_PFX','GP_TLS_PASSWORD','GP_TLS_SHA256','GP_TEST_SPKI'){
    $tlsOld[$key]=[Environment]::GetEnvironmentVariable($key)
}
$env:GP_TLS_PASSWORD=New-TestSecret
$env:GP_TLS_PFX=Join-Path $tlsFolder 'test.pfx'
$cert=& "$root/tools/postgres/local-tls.ps1" -Path $env:GP_TLS_PFX
$env:GP_TLS_SHA256=$cert.Sha256
$env:GP_TEST_SPKI=$cert.Spki
. "$root/tools/analytics/https.ps1"
function Close-TestTls {
    $https.Dispose()
    Remove-Item -LiteralPath (Join-Path $tlsFolder 'test.pfx')
    foreach($key in $tlsOld.Keys){[Environment]::SetEnvironmentVariable($key,$tlsOld[$key])}
}
