using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace GamePilot.Server;

internal sealed class LocalAccess
{
    readonly byte[] read,write;
    public LocalAccess()
    {
        static string Secret(string key)=>DatabaseTools.Env(key) is string value &&
            Regex.IsMatch(value,@"\A[A-F0-9a-f]{64}\z") ? value : throw new InvalidOperationException();
        var viewer=Secret("GP_VIEW_KEY");
        var ingest=Secret("GP_INGEST_KEY");
        if(viewer.Equals(ingest,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
        read=Encoding.ASCII.GetBytes("Basic "+Convert.ToBase64String(Encoding.ASCII.GetBytes("viewer:"+viewer)));
        write=Encoding.ASCII.GetBytes("Bearer "+ingest);
    }

    public bool Allow(HttpContext context)
    {
        var request=context.Request;
        if(HttpMethods.IsGet(request.Method) && request.Path=="/api/health") return true;
        bool post=HttpMethods.IsPost(request.Method);
        if(post && request.Path.Value is not ("/api/v1/demo/days" or "/api/v1/lab/days") ||
           !post && !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            context.Response.StatusCode=403;
            return false;
        }
        var supplied=Encoding.UTF8.GetBytes(request.Headers.Authorization.ToString());
        if(CryptographicOperations.FixedTimeEquals(supplied,post?write:read)) return true;
        context.Response.StatusCode=401;
        context.Response.Headers.WWWAuthenticate=post?"Bearer":"Basic realm=\"GamePilot Console\"";
        return false;
    }
}
