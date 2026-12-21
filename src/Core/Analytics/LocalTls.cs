using System.Net.Security;
using System.Security.Cryptography;

namespace GamePilot.Core.Analytics;

public static class LocalTls
{
    public static HttpClientHandler Handler()
    {
        var handler=new HttpClientHandler {UseProxy=false,AllowAutoRedirect=false,UseCookies=false};
        if(Environment.GetEnvironmentVariable("GP_TLS_SHA256") is {Length:>0} pin)
        {
            var expected=Convert.FromHexString(pin);
            handler.ServerCertificateCustomValidationCallback=(r,cert,_,errors)=>
                r.RequestUri?.Authority=="127.0.0.1:5187" && cert!=null &&
                (errors & ~SslPolicyErrors.RemoteCertificateChainErrors)==0 &&
                DateTime.Now>=cert.NotBefore && DateTime.Now<=cert.NotAfter &&
                CryptographicOperations.FixedTimeEquals(expected,cert.GetCertHash(HashAlgorithmName.SHA256));
        }
        return handler;
    }
}
