# Synthetic time boundaries without changing the computer or database clock.
foreach($limit in 'idle','absolute'){
    $sample=New-TestSecret
    $digest=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Convert]::FromHexString($sample)))
    $id=[guid]::NewGuid()
    $null=Read-Sql "INSERT INTO gp_identity.sessions(id,account,generation,digest) SELECT '$id',name,generation,decode('$digest','hex') FROM gp_identity.accounts WHERE name='player'"
    foreach($expected in 200,401){
        $req=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,'/api/me')
        $req.Headers.Add('Cookie',"__Host-gp=$sample")
        $resp=$https.Send($req)
        try{Assert-Result ([int]$resp.StatusCode -eq $expected) "session $limit boundary $expected"}
        finally{$resp.Dispose();$req.Dispose()}
        if($expected -eq 200){
            $set=if($limit -eq 'idle'){"seen=now()-interval '31 minutes'"}else{"expires=now()-interval '1 second'"}
            $null=Read-Sql "UPDATE gp_identity.sessions SET $set WHERE id='$id'"
        }
    }
}
$null=Read-Sql "INSERT INTO gp_identity.challenges(email,purpose,digest,issued) VALUES('expired@example.invalid','verify',decode('$digest','hex'),now()-interval '16 minutes')"
$null=Invoke-LocalApi '/api/auth/complete' $null POST @{purpose='verify';token=$sample;username='expired';password=(New-TestSecret)} 400
Assert-Result ((Read-Sql "SELECT count(*) FROM gp_identity.accounts WHERE name='expired'") -eq 0) 'expired verification link rejected'
Assert-Result ((Read-Sql "SELECT NOT has_table_privilege('gp_runtime','gp_identity.challenges','SELECT') AND NOT has_table_privilege('gp_backup','gp_identity.sessions','SELECT')") -eq 't') 'challenge and session table privileges'
