using System.Net.Mail;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace GamePilot.Server;

internal sealed partial class AccountAccess
{
    const string Cookie="__Host-gp";
    internal sealed record Login(string LoginId,string Password);
    internal sealed record EmailRequest(string Email,string Purpose);
    internal sealed record Completion(string Token,string Purpose,string? Username,string Password);
    static byte[]? Digest(string? value)=>value is {Length:64} && value.All(char.IsAsciiHexDigit)
        ? SHA256.HashData(Convert.FromHexString(value)):null;
    static CookieOptions CookieSettings=>new(){
        Path="/",HttpOnly=true,Secure=true,SameSite=SameSiteMode.Strict,MaxAge=TimeSpan.FromDays(7)
    };
    static readonly FixedWindowRateLimiter requests=new(new FixedWindowRateLimiterOptions {
        PermitLimit=30,Window=TimeSpan.FromMinutes(1),QueueLimit=0 });

    async Task<Principal?> CurrentAsync(HttpContext c)
    {
        if(Digest(c.Request.Cookies[Cookie]) is not {} digest) return null;
        await using var cmd=db.CreateCommand("""
            UPDATE gp_identity.sessions s SET seen=now() FROM gp_identity.accounts a
            WHERE s.digest=$1 AND a.name=s.account AND a.enabled AND a.generation=s.generation
              AND s.seen>now()-interval '30 minutes' AND s.expires>now()
            RETURNING a.name,a.kind,a.generation,s.id,a.subject
            """);
        cmd.Parameters.AddWithValue(digest);
        await using var rows=await cmd.ExecuteReaderAsync(c.RequestAborted);
        if(!await rows.ReadAsync(c.RequestAborted))return null;
        c.Items["session"]=rows.GetGuid(3);
        c.Items["subject"]=rows.GetGuid(4);
        return new(rows.GetString(0),rows.GetString(1),rows.GetInt64(2));
    }

    void MapWebIdentity(WebApplication app)
    {
        MapWechat(app);
        app.MapGet("/api/auth/status",async (HttpContext c)=>{
            var current=await CurrentAsync(c);
            return Results.Ok(new {name=current?.Name,kind=current?.Kind,subject=c.Items["subject"],wechat=wechat!=null,linked=current!=null && await LinkedAsync(current.Name)});
        });
        app.MapPost("/api/auth/login",LoginAsync);
        app.MapPost("/api/auth/email",EmailAsync);
        app.MapPost("/api/auth/complete",CompleteAsync);
        app.MapPost("/api/auth/logout",async (HttpContext c)=>{
            if(Digest(c.Request.Cookies[Cookie]) is {} digest)
            {
                await using var cmd=db.CreateCommand("DELETE FROM gp_identity.sessions WHERE digest=$1");
                cmd.Parameters.AddWithValue(digest);
                await cmd.ExecuteNonQueryAsync(c.RequestAborted);
            }
            ClearCookie(c);
            return Results.NoContent();
        });
        app.MapGet("/api/me/sessions",async (HttpContext c)=>{
            var user=(Principal)c.Items["account"]!;
            await using var cmd=db.CreateCommand("""
                SELECT id,started,seen,expires FROM gp_identity.sessions
                WHERE account=$1 AND generation=$2 AND expires>now()
                  AND seen>now()-interval '30 minutes' ORDER BY started DESC
                """);
            cmd.Parameters.AddWithValue(user.Name);
            cmd.Parameters.AddWithValue(user.Generation);
            var list=new List<object>();
            await using var rows=await cmd.ExecuteReaderAsync(c.RequestAborted);
            while(await rows.ReadAsync(c.RequestAborted))
                list.Add(new {id=rows.GetGuid(0),started=rows.GetDateTime(1),seen=rows.GetDateTime(2),
                    expires=rows.GetDateTime(3),current=rows.GetGuid(0).Equals(c.Items["session"])});
            return Results.Ok(list);
        });
        app.MapDelete("/api/me/sessions/{id:guid}",async (Guid id,HttpContext c)=>{
            await using var cmd=db.CreateCommand("DELETE FROM gp_identity.sessions WHERE id=$1 AND account=$2");
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(((Principal)c.Items["account"]!).Name);
            if(await cmd.ExecuteNonQueryAsync(c.RequestAborted)!=1)return Results.NotFound();
            if(id.Equals(c.Items["session"])) ClearCookie(c);
            return Results.NoContent();
        });
    }

    static void ClearCookie(HttpContext c)=>c.Response.Cookies.Delete(Cookie,new CookieOptions{
        Path="/",Secure=true,HttpOnly=true,SameSite=SameSiteMode.Strict});

    async Task<IResult> LoginAsync(Login input,HttpContext c)
    {
        using var lease=attempts.AttemptAcquire();
        if(!lease.IsAcquired || !await hashing.WaitAsync(0))return Results.StatusCode(429);
        try
        {
            if(input.LoginId is not {Length:>=3 and <=254} || input.Password is not {Length:>=1 and <=128})
                return Results.Unauthorized();
            await using var con=await db.OpenConnectionAsync(c.RequestAborted);
            await using var find=new NpgsqlCommand("""
                SELECT name,password_hash,generation FROM gp_identity.accounts
                WHERE enabled AND (name=$1 OR (email=$1 AND verified_at IS NOT NULL))
                """,con);
            find.Parameters.AddWithValue(input.LoginId.Trim().ToLowerInvariant());
            string name="",hash=dummy;
            long generation=0;
            await using(var rows=await find.ExecuteReaderAsync(c.RequestAborted))
                if(await rows.ReadAsync(c.RequestAborted))
                    (name,hash,generation)=(rows.GetString(0),rows.GetString(1),rows.GetInt64(2));
            if(Accounts.Hasher.VerifyHashedPassword(name,hash,input.Password)==PasswordVerificationResult.Failed || name=="")
                return Results.Unauthorized();
            return await IssueSessionAsync(con,name,generation,c);
        }
        finally{hashing.Release();}
    }

    static async Task<IResult> IssueSessionAsync(NpgsqlConnection con,string name,long generation,HttpContext c)
    {
            var secret=RandomNumberGenerator.GetBytes(32);
            await using var tx=await con.BeginTransactionAsync(c.RequestAborted);
            await using var insert=new NpgsqlCommand("""
                INSERT INTO gp_identity.sessions(id,digest,account,generation)
                SELECT $1,$2,name,generation FROM gp_identity.accounts WHERE name=$3 AND generation=$4 AND enabled
                """,con,tx);
            insert.Parameters.AddWithValue(Guid.NewGuid());
            insert.Parameters.AddWithValue(SHA256.HashData(secret));
            insert.Parameters.AddWithValue(name);
            insert.Parameters.AddWithValue(generation);
            if(await insert.ExecuteNonQueryAsync(c.RequestAborted)!=1)return Results.Unauthorized();
            await using var cleanup=new NpgsqlCommand("""
                DELETE FROM gp_identity.sessions WHERE expires<=now() OR seen<=now()-interval '30 minutes'
                  OR (account=$1 AND generation<>$2) OR id IN
                    (SELECT id FROM gp_identity.sessions WHERE account=$1 ORDER BY started DESC OFFSET 10)
                """,con,tx);
            cleanup.Parameters.AddWithValue(name);
            cleanup.Parameters.AddWithValue(generation);
            await cleanup.ExecuteNonQueryAsync(c.RequestAborted);
            await tx.CommitAsync(c.RequestAborted);
            c.Response.Cookies.Append(Cookie,Convert.ToHexString(secret),CookieSettings);
            return Results.NoContent();
    }

    async Task<IResult> EmailAsync(EmailRequest input,MailDelivery mail,HttpContext c)
    {
        using var lease=requests.AttemptAcquire();
        if(!lease.IsAcquired)return Results.StatusCode(429);
        var email=input.Email?.Trim().ToLowerInvariant();
        if(input.Purpose is not ("verify" or "reset") || email is not {Length:>=5 and <=254} ||
           !MailAddress.TryCreate(email,out var address) || address.Address!=email ||
           !address.Host.Contains('.') || email.Any(ch=>ch<'!' || ch>'~'))return Results.BadRequest();
        var secret=RandomNumberGenerator.GetBytes(32);
        await using var con=await db.OpenConnectionAsync(c.RequestAborted);
        await using var tx=await con.BeginTransactionAsync(c.RequestAborted);
        await using var cmd=new NpgsqlCommand("SELECT gp_identity.challenge($1,$2,$3)",con,tx);
        cmd.Parameters.AddWithValue(email);
        cmd.Parameters.AddWithValue(input.Purpose);
        cmd.Parameters.AddWithValue(SHA256.HashData(secret));
        if(await cmd.ExecuteScalarAsync(c.RequestAborted) is true)
        {
            await using var enqueue=new NpgsqlCommand("INSERT INTO gp_identity.outbox(id,digest,payload) VALUES ($1,$2,$3)",con,tx);
            enqueue.Parameters.AddWithValue(Guid.NewGuid());
            enqueue.Parameters.AddWithValue(SHA256.HashData(secret));
            enqueue.Parameters.AddWithValue(mail.Protect(address.Address,input.Purpose,Convert.ToHexString(secret)));
            await enqueue.ExecuteNonQueryAsync(c.RequestAborted);
        }
        await tx.CommitAsync(c.RequestAborted);
        mail.Signal();
        return Results.Accepted();
    }

    async Task<IResult> CompleteAsync(Completion input,HttpContext c)
    {
        using var lease=attempts.AttemptAcquire();
        if(!lease.IsAcquired || !await hashing.WaitAsync(0))return Results.StatusCode(429);
        try
        {
            var name=input.Username??"";
            if(input.Purpose is not ("verify" or "reset") || (input.Purpose=="verify" && !Accounts.Valid(name))
               || input.Password is not {Length:>=16 and <=128} || string.IsNullOrWhiteSpace(input.Password)
               || Digest(input.Token) is not {} digest)return Results.BadRequest();
            await using var cmd=db.CreateCommand("SELECT gp_identity.complete($1,$2,$3,$4)");
            cmd.Parameters.AddWithValue(input.Purpose);
            cmd.Parameters.AddWithValue(digest);
            cmd.Parameters.AddWithValue(name);
            cmd.Parameters.AddWithValue(Accounts.Hasher.HashPassword(name,input.Password));
            try{
                if(await cmd.ExecuteScalarAsync(c.RequestAborted) is not true)return Results.BadRequest();
            }
            catch(PostgresException e) when(e.SqlState==PostgresErrorCodes.UniqueViolation){return Results.Conflict();}
            return Results.NoContent();
        }
        finally{hashing.Release();}
    }
}
