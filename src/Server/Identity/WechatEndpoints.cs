using Npgsql;

namespace GamePilot.Server;

internal sealed partial class AccountAccess
{
    readonly HttpClient provider=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=false})
        { Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=16384 };
    WechatFlow? wechat;
    internal record Proof(string ProofKey,string Code);
    async Task<bool> LinkedAsync(string name)
    {
        await using var cmd=db.CreateCommand("SELECT EXISTS(SELECT FROM gp_identity.wechat WHERE account=$1)");
        cmd.Parameters.AddWithValue(name);
        return await cmd.ExecuteScalarAsync() is true;
    }

    void MapWechat(WebApplication app)
    {
        if(Deployment.Cloud && DatabaseTools.Env("GP_WECHAT_APP_ID") is {Length:>0} id)
            wechat=new(id,Deployment.Required("GP_WECHAT_SECRET"),Deployment.Origin,provider,TimeProvider.System);
        app.MapPost("/api/auth/wechat/start",async (HttpContext c,bool bind,int? port)=>{
            if(wechat==null)return Results.NotFound();
            using var limit=requests.AttemptAcquire();
            if(!limit.IsAcquired)return Results.StatusCode(429);
            var user=await CurrentAsync(c);
            if(bind ? user?.Kind!="player" : user!=null)return Results.Unauthorized();
            if(port!=null && port is <49152 or >65535)return Results.BadRequest();
            var challenge=wechat.Start((Guid?)c.Items["subject"],port??0);
            return challenge==null?Results.StatusCode(429):Results.Ok(challenge);
        });
        app.MapGet("/api/auth/wechat/callback",async (HttpContext c,string state,string code)=>{
            if(wechat==null)return Results.NotFound();
            try
            {
                var grant=await wechat.Exchange(state,code,c.RequestAborted);
                if(grant==null)return Results.BadRequest();
                var purpose=grant.Owner==null?"登录":"绑定";
                if(grant.ReturnPage is string html)return Results.Content(html,"text/html; charset=utf-8");
                return Results.Text($"GamePilot 微信{purpose}确认码为 {grant.Code}。请在发起操作的桌面客户端输入，2 分钟内有效。切勿转发，非本人发起请关闭此页。");
            }
            catch(Exception){return Results.StatusCode(502);}
        });
        app.MapPost("/api/auth/wechat/finish",FinishWechatAsync);
        app.MapDelete("/api/me/wechat",async (HttpContext c)=>{
            if(await CurrentAsync(c) is not {Kind:"player"} user)return Results.Unauthorized();
            await using var cmd=db.CreateCommand("DELETE FROM gp_identity.wechat WHERE account=$1");
            cmd.Parameters.AddWithValue(user.Name);
            await cmd.ExecuteNonQueryAsync(c.RequestAborted);
            return Results.NoContent();
        });
    }

    async Task<IResult> FinishWechatAsync(HttpContext c,Proof input)
    {
        if(wechat==null || input.ProofKey is not {Length:64})return Results.BadRequest();
        var current=await CurrentAsync(c);
        var grant=wechat.Finish(input.ProofKey,input.Code,(Guid?)c.Items["subject"]);
        if(grant==null)return Results.Unauthorized();
        await using var con=await db.OpenConnectionAsync(c.RequestAborted);
        if(current!=null)
        {
            if(current.Kind!="player")return Results.Unauthorized();
            await using var bind=new NpgsqlCommand("""
                INSERT INTO gp_identity.wechat(account,identity_hash)
                SELECT name,$1 FROM gp_identity.accounts WHERE name=$2 AND generation=$3 AND enabled
                    AND EXISTS(SELECT FROM gp_identity.sessions WHERE id=$4 AND account=$2 AND generation=$3)
                ON CONFLICT DO NOTHING
                """,con);
            bind.Parameters.AddWithValue(grant.Identity);
            bind.Parameters.AddWithValue(current.Name);
            bind.Parameters.AddWithValue(current.Generation);
            bind.Parameters.AddWithValue((Guid)c.Items["session"]!);
            return await bind.ExecuteNonQueryAsync(c.RequestAborted)==1?Results.NoContent():Results.Conflict();
        }
        await using var find=new NpgsqlCommand("""
            SELECT a.name,a.generation FROM gp_identity.accounts a JOIN gp_identity.wechat w ON a.name=w.account
            WHERE a.enabled AND a.kind='player' AND w.identity_hash=$1
            """,con);
        find.Parameters.AddWithValue(grant.Identity);
        string name;
        long version;
        await using(var rows=await find.ExecuteReaderAsync(c.RequestAborted))
        {
            if(!await rows.ReadAsync(c.RequestAborted))return Results.NotFound();
            (name,version)=(rows.GetString(0),rows.GetInt64(1));
        }
        return await IssueSessionAsync(con,name,version,c);
    }
}
