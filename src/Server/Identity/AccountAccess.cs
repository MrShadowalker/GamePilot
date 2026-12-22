using Npgsql;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;

namespace GamePilot.Server;

internal sealed partial class AccountAccess(NpgsqlDataSource db) : IDisposable
{
    readonly FixedWindowRateLimiter attempts=new(new FixedWindowRateLimiterOptions {
        PermitLimit=120,Window=TimeSpan.FromMinutes(1),QueueLimit=0 });
    readonly SemaphoreSlim hashing=new(3,3);
    readonly string dummy=Accounts.Hasher.HashPassword("unknown",Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    public void Dispose(){downloads.Dispose();downloadRequests.Dispose();catalogSigner?.Dispose();uploads.Dispose();provider.Dispose();attempts.Dispose();hashing.Dispose();}

    public async Task<bool> AllowAsync(HttpContext context)
    {
        var r=context.Request;
        if(!r.IsHttps) return Deny(context,403);
        if(HttpMethods.IsGet(r.Method) && r.Path=="/api/health") return true;
        if(!Deployment.Cloud && HttpMethods.IsGet(r.Method) && r.Path.StartsWithSegments("/api/catalog"))return true;
        var auth=r.Headers.Authorization.ToString();
        var token=context.RequestAborted;
        if(HttpMethods.IsPost(r.Method) && r.Path.Value is "/api/v1/demo/days" or "/api/v1/lab/days")
        {
            if(auth.StartsWith("Bearer ",StringComparison.Ordinal) && auth.Length==71 && auth[7..].All(char.IsAsciiHexDigit))
            {
                await using var device=db.CreateCommand("""
                    SELECT EXISTS(SELECT FROM gp_identity.devices d JOIN gp_identity.accounts a ON a.name=d.account
                    WHERE digest=$1 AND revoked IS NULL AND expires>now() AND enabled AND kind='player')
                    """);
                device.Parameters.AddWithValue(SHA256.HashData(Convert.FromHexString(auth[7..])));
                if(await device.ExecuteScalarAsync(token) is true) return true;
            }
            return Deny(context,401,"Bearer");
        }
        bool management=r.Path.StartsWithSegments("/api/admin");
        bool shell=r.Path=="/" || r.Path=="/index.html" || r.Path.StartsWithSegments("/assets");
        if((shell || r.Path=="/api/auth/wechat/callback" || r.Path=="/api/auth/status") && r.Method is "GET" or "HEAD") return true;
        if(r.Path.Value is "/api/auth/login" or "/api/auth/email" or "/api/auth/complete" or "/api/auth/logout" or "/api/auth/wechat/start" or "/api/auth/wechat/finish" && HttpMethods.IsPost(r.Method))
            return r.Headers["X-GamePilot-Local"]=="1" || Deny(context,403);
        bool personal=r.Path.StartsWithSegments("/api/me");
        if(!HttpMethods.IsGet(r.Method) && !HttpMethods.IsHead(r.Method) &&
            !((personal || management) && r.Method is "POST" or "DELETE" && r.Headers["X-GamePilot-Local"]=="1"))
            return Deny(context,403);
        if(auth.Length==0)
        {
            var principal=await CurrentAsync(context);
            if(principal==null) return Deny(context,401,"Session");
            if((management && principal.Kind!="admin") || (!personal && principal.Kind=="player"))
                return Deny(context,403);
            context.Items["account"]=principal;
            return true;
        }
        if(Deployment.Cloud) return Deny(context,401,"Session");
        if(!auth.StartsWith("Basic ",StringComparison.OrdinalIgnoreCase) || auth.Length>256) return Deny(context,401);
        using var lease=attempts.AttemptAcquire();
        if(!lease.IsAcquired || !await hashing.WaitAsync(2000,token)) return Deny(context,429);
        try
        {
            string[] pair;
            try {pair=Encoding.UTF8.GetString(Convert.FromBase64String(auth[6..])).Split(':',2);}
            catch(FormatException){return Deny(context,401);}
            if(pair.Length!=2 || !Accounts.Valid(pair[0])) return Deny(context,401);
            await using var cmd=db.CreateCommand("SELECT password_hash,kind,generation FROM gp_identity.accounts WHERE name=$1 AND enabled");
            cmd.Parameters.AddWithValue(pair[0]);
            await using var rows=await cmd.ExecuteReaderAsync(token);
            var known=await rows.ReadAsync(token);
            var result=Accounts.Hasher.VerifyHashedPassword(pair[0],known?rows.GetString(0):dummy,pair[1]);
            if(!known || result==Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed) return Deny(context,401);
            var kind=rows.GetString(1);
            if((management && kind!="admin") || (!personal && !shell && kind=="player"))
                return Deny(context,403);
            context.Items["account"]=new Principal(pair[0],kind,rows.GetInt64(2));
            return true;
        }
        finally {hashing.Release();}
    }

    static bool Deny(HttpContext c,int code,string scheme="Basic realm=\"GamePilot Console\"")
    {
        c.Response.StatusCode=code;
        if(code==401) c.Response.Headers.WWWAuthenticate=scheme;
        return false;
    }
    sealed record Principal(string Name,string Kind,long Generation);
    internal sealed record Enrollment(string Label,int Days);

    public void Map(WebApplication app)
    {
        MapOperations(app,db);
        MapWebIdentity(app);
        MapProfiles(app);
        MapPreferences(app);
        if(!Deployment.Cloud)MapMarket(app);
        static Principal User(HttpContext c)=>(Principal)c.Items["account"]!;
        app.MapGet("/api/me",(HttpContext c)=>Results.Ok(new {User(c).Name,User(c).Kind}));
        app.MapGet("/api/me/devices",async (HttpContext c)=>{
            await using var cmd=db.CreateCommand("""
                SELECT id,label,issued,expires,revoked FROM gp_identity.devices
                WHERE account=$1 ORDER BY issued DESC
                """);
            cmd.Parameters.AddWithValue(User(c).Name);
            var list=new List<object>();
            await using var rows=await cmd.ExecuteReaderAsync(c.RequestAborted);
            while(await rows.ReadAsync(c.RequestAborted))
                list.Add(new {id=rows.GetGuid(0),label=rows.GetString(1),issued=rows.GetDateTime(2),
                    expires=rows.GetDateTime(3),revoked=rows.IsDBNull(4)?(DateTime?)null:rows.GetDateTime(4)});
            return Results.Ok(list);
        });
        app.MapPost("/api/me/devices",IssueAsync);
        app.MapDelete("/api/me/devices/{id:guid}",async (Guid id,HttpContext c)=>{
            await using var cmd=db.CreateCommand("""
                SELECT gp_identity.revoke_device($1,$2)
                """);
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(User(c).Name);
            return await cmd.ExecuteScalarAsync(c.RequestAborted) is true ? Results.NoContent() : Results.NotFound();
        });
    }

    async Task<IResult> IssueAsync(Enrollment input,HttpContext c)
    {
        var user=(Principal)c.Items["account"]!;
        if(user.Kind!="player") return Results.StatusCode(403);
        if(input.Label is not { Length:>=1 and <=48 } || input.Label.Any(char.IsControl) ||
           string.IsNullOrWhiteSpace(input.Label) || input.Days is <1 or >90) return Results.BadRequest();
        var secret=RandomNumberGenerator.GetBytes(32);
        Guid id=Guid.NewGuid();
        await using var cmd=db.CreateCommand("SELECT gp_identity.issue($1,$2,$3,$4,$5,$6)");
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(input.Label);
        cmd.Parameters.AddWithValue(SHA256.HashData(secret));
        cmd.Parameters.AddWithValue(input.Days);
        cmd.Parameters.AddWithValue(user.Name);
        cmd.Parameters.AddWithValue(user.Generation);
        if(await cmd.ExecuteScalarAsync(c.RequestAborted) is not DateTime expires) return Results.StatusCode(403);
        return Results.Ok(new {id,expires,token=Convert.ToHexString(secret)});
    }
}
