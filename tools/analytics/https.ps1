if(!('GamePilotLocalClient' -as [type])){
    Add-Type -TypeDefinition @'
using System;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography;
public static class GamePilotLocalClient {
    public static HttpClient Create(string pin) {
        var h=new HttpClientHandler {UseProxy=false,AllowAutoRedirect=false,UseCookies=false};
        if(!string.IsNullOrEmpty(pin)) h.ServerCertificateCustomValidationCallback=(r,c,chain,errors)=>
            r.RequestUri.Authority=="127.0.0.1:5187" && c!=null &&
            (errors & ~SslPolicyErrors.RemoteCertificateChainErrors)==0 &&
            DateTime.Now>=c.NotBefore && DateTime.Now<=c.NotAfter &&
            string.Equals(c.GetCertHashString(HashAlgorithmName.SHA256),pin,StringComparison.OrdinalIgnoreCase);
        return new HttpClient(h){BaseAddress=new Uri("https://127.0.0.1:5187/"),Timeout=TimeSpan.FromSeconds(6)};
    }
}
'@
}
$https=[GamePilotLocalClient]::Create($env:GP_TLS_SHA256)
function Invoke-LocalApi($Path,$Auth=$null,$Method='GET',$Body=$null,$Status=200){
    $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::new($Method),$Path)
    $request.Headers.Add('X-GamePilot-Local','1')
    if($Auth){$request.Headers.Add('Authorization',[string]$Auth)}
    if($null -ne $Body){$request.Content=[Net.Http.StringContent]::new(($Body|ConvertTo-Json -Compress),[Text.Encoding]::UTF8,'application/json')}
    try{
        $response=$https.Send($request)
        if([int]$response.StatusCode -ne $Status){throw "Unexpected $($response.StatusCode) for $Method $Path"}
        return $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    }finally{
        $request.Dispose()
        if($response){$response.Dispose()}
    }
}
