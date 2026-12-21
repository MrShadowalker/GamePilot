function New-TestSecret { [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)) }
$env:GP_VIEW_KEY=New-TestSecret
$env:GP_INGEST_KEY=New-TestSecret
$viewer=@{Authorization='Basic '+[Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes("viewer:"+$env:GP_VIEW_KEY))}
