using Microsoft.AspNetCore.Http.Features;
using Npgsql;
using System.Security.Cryptography;
using System.Text.Json;
using GamePilot.Core;

namespace GamePilot.Server;

internal sealed partial class AccountAccess
{
    const int PackageLimit=16*1024*1024;
    readonly SemaphoreSlim uploads=new(2,2);
    sealed record Decision(string Action,string Reason);
    void MapMarket(WebApplication app)
    {
        app.MapGet("/api/catalog",()=>Listings(null,true));
        app.MapGet("/api/catalog/{ticket:guid}",(Guid ticket)=>Download(ticket,false));
        app.MapGet("/api/admin/market",()=>Listings(null,false));
        app.MapGet("/api/admin/market/{ticket:guid}",(Guid ticket)=>Download(ticket,true));
        app.MapGet("/api/me/market",async (HttpContext c)=>{
            if(await Actor(c,"player") is not Guid actor)return Results.StatusCode(403);
            await using var cmd=db.CreateCommand("SELECT code FROM gp_market.developers WHERE subject=$1");
            cmd.Parameters.AddWithValue(actor);
            var code=await cmd.ExecuteScalarAsync();
            return code==null?Results.Ok(new{code=(Guid?)null,items=Array.Empty<object>()}):await Listings((Guid)code,false);
        });
        app.MapPost("/api/me/market/enroll",async (HttpContext c)=>{
            if(await Actor(c,"player") is not Guid actor)return Results.StatusCode(403);
            await using var cmd=db.CreateCommand("INSERT INTO gp_market.developers(subject) VALUES($1) ON CONFLICT DO NOTHING");
            cmd.Parameters.AddWithValue(actor);
            await cmd.ExecuteNonQueryAsync();
            return Results.NoContent();
        });
        app.MapPost("/api/me/market/upload",(Func<HttpContext,Task<IResult>>)Upload);
        app.MapPost("/api/me/market/{ticket:guid}",(Guid ticket,Decision input,HttpContext c)=>DecideMarket(ticket,input,c,false));
        app.MapPost("/api/admin/market/{ticket:guid}",(Guid ticket,Decision input,HttpContext c)=>DecideMarket(ticket,input,c,true));
    }

    async Task<Guid?> Actor(HttpContext c,string kind)
    {
        if(c.Items["account"] is not Principal p||p.Kind!=kind)return null;
        await using var cmd=db.CreateCommand("SELECT subject FROM gp_identity.accounts WHERE name=$1 AND generation=$2 AND enabled AND kind=$3");
        cmd.Parameters.AddWithValue(p.Name);
        cmd.Parameters.AddWithValue(p.Generation);
        cmd.Parameters.AddWithValue(kind);
        return await cmd.ExecuteScalarAsync(c.RequestAborted) as Guid?;
    }

    async Task<IResult> Listings(Guid? code,bool visible)
    {
        var filter=visible?"p.status='published' AND a.enabled":code!=null?"p.developer=$1":"true";
        var audit=visible?"'[]'":"""
            (SELECT coalesce(jsonb_agg(jsonb_build_object('action',h.action,'reason',h.reason,'at',h.recorded)
                ORDER BY recorded DESC),'[]') FROM gp_market.history h WHERE h.ticket=p.ticket)
            """;
        await using var cmd=db.CreateCommand($"""
            SELECT p.ticket,p.info,p.fingerprint,p.digest,p.sha,octet_length(p.payload),p.status,p.changed,{audit}
              FROM gp_market.packages p JOIN gp_market.developers d ON d.code=p.developer
              JOIN gp_identity.accounts a ON a.subject=d.subject WHERE {filter} ORDER BY p.changed DESC,p.ticket
            """);
        if(code.HasValue)cmd.Parameters.AddWithValue(code.Value);
        await using var rows=await cmd.ExecuteReaderAsync();
        List<object> items=[];
        while(await rows.ReadAsync())items.Add(new{
            ticket=rows.GetGuid(0),info=JsonSerializer.Deserialize<JsonElement>(rows.GetString(1)),
            fingerprint=rows.GetString(2),digest=rows.GetString(3),sha=rows.GetString(4),size=rows.GetInt32(5),
            status=rows.GetString(6),changed=rows.GetDateTime(7),history=JsonSerializer.Deserialize<JsonElement>(rows.GetString(8))
        });
        return Results.Ok(new{code,items});
    }

    async Task<IResult> Download(Guid ticket,bool inspect)
    {
        await using var cmd=db.CreateCommand("""
            SELECT p.payload,p.sha FROM gp_market.packages p JOIN gp_market.developers d ON d.code=p.developer
              JOIN gp_identity.accounts a ON a.subject=d.subject
              WHERE p.ticket=$1 AND ((p.status='published' AND a.enabled) OR ($2 AND p.status='pending'))
            """);
        cmd.Parameters.AddWithValue(ticket);
        cmd.Parameters.AddWithValue(inspect);
        await using var row=await cmd.ExecuteReaderAsync();
        if(!await row.ReadAsync())return Results.NotFound();
        var bytes=(byte[])row[0];
        if(Convert.ToHexString(SHA256.HashData(bytes))!=row.GetString(1))return Results.StatusCode(503);
        return Results.File(bytes,"application/octet-stream",ticket+".gppkg");
    }

    async Task<IResult> Upload(HttpContext c)
    {
        if(await Actor(c,"player") is not Guid actor)return Results.StatusCode(403);
        if(c.Request.ContentType!="application/octet-stream")return Results.StatusCode(415);
        if(c.Request.ContentLength is not (>0 and <=PackageLimit))return Results.StatusCode(413);
        if(!uploads.Wait(0))return Results.StatusCode(429);
        try
        {
            var limit=c.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if(limit is {IsReadOnly:false})limit.MaxRequestBodySize=PackageLimit;
            var bytes=new byte[(int)c.Request.ContentLength.Value];
            await c.Request.Body.ReadExactlyAsync(bytes,c.RequestAborted);
            var dir=Directory.CreateTempSubdirectory("gp-review-");
            try
            {
                string file=Path.Combine(dir.FullName,"incoming.gppkg");
                await File.WriteAllBytesAsync(file,bytes,c.RequestAborted);
                using var stage=PluginArchive.Stage(file,dir.FullName);
                return await Submit(actor,stage.Plugin,bytes);
            }
            finally{dir.Delete(true);}
        }
        catch(Exception e) when(e is InvalidDataException or CryptographicException or ArgumentException or IOException or JsonException)
        {return Results.BadRequest();}
        finally{uploads.Release();}
    }
}
