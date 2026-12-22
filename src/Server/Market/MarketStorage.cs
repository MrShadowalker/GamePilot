using Microsoft.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading.RateLimiting;

namespace GamePilot.Server;

internal interface IPackageObjects
{
    Task Put(Guid ticket,byte[] bytes);
    Task<byte[]> Read(Guid ticket,CancellationToken ct);
    void Delete(Guid ticket);
}

// Only server-generated tickets become file names. No public file route.
internal sealed class FileObjects(string directory):IPackageObjects
{
    readonly string root=Directory.CreateDirectory(Path.Combine(Path.GetFullPath(directory),"gp-market-v1")).FullName;
    string FileName(Guid ticket)=>Path.Combine(root,ticket.ToString("N")+".blob");
    public async Task Put(Guid ticket,byte[] bytes)
    {
        await using var file=new FileStream(FileName(ticket),FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
        try
        {
            await file.WriteAsync(bytes);
            file.Flush(true);
        }
        catch
        {
            await file.DisposeAsync();
            Delete(ticket);
            throw;
        }
    }
    public async Task<byte[]> Read(Guid ticket,CancellationToken ct)
    {
        var file=new FileInfo(FileName(ticket));
        if(file.Length>16*1024*1024||file.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException();
        return await File.ReadAllBytesAsync(file.FullName,ct);
    }
    public void Delete(Guid ticket)=>File.Delete(FileName(ticket));
}

internal sealed partial class AccountAccess
{
    readonly IPackageObjects? objects=!Deployment.Cloud && DatabaseTools.Env("GP_MARKET_OBJECT_ROOT") is {Length:>0} path
        ?new FileObjects(path):null;
    readonly ConcurrencyLimiter downloads=new(new(){PermitLimit=4,QueueLimit=0});
    readonly FixedWindowRateLimiter downloadRequests=new(new(){PermitLimit=90,Window=TimeSpan.FromMinutes(1),QueueLimit=0});
    async Task<IResult> Download(Guid ticket,bool inspect,HttpContext c)
    {
        using var quota=downloadRequests.AttemptAcquire();
        if(!quota.IsAcquired)return Results.StatusCode(429);
        var lease=downloads.AttemptAcquire();
        c.Response.RegisterForDispose(lease);
        if(!lease.IsAcquired)return Results.StatusCode(429);
        await using var cmd=db.CreateCommand("""
            SELECT p.payload,p.sha,p.external_blob FROM gp_market.packages p JOIN gp_market.developers d ON d.code=p.developer
              JOIN gp_identity.accounts a ON a.subject=d.subject
              WHERE p.ticket=$1 AND p.purged IS NULL AND ((p.status='published' AND a.enabled) OR ($2 AND p.status='pending'))
            """);
        cmd.Parameters.AddWithValue(ticket);
        cmd.Parameters.AddWithValue(inspect);
        await using var row=await cmd.ExecuteReaderAsync(c.RequestAborted);
        if(!await row.ReadAsync(c.RequestAborted))return Results.NotFound();
        var bytes=row.GetBoolean(2)?await (objects??throw new InvalidOperationException()).Read(ticket,c.RequestAborted):(byte[])row[0];
        var hash=row.GetString(1);
        if(Convert.ToHexString(SHA256.HashData(bytes))!=hash)return Results.StatusCode(503);
        return Results.File(bytes,"application/octet-stream",ticket+".gppkg",
            entityTag:new EntityTagHeaderValue("\""+hash+"\""),enableRangeProcessing:true);
    }
    async Task<IResult> StorageStats()
    {
        await using var cmd=db.CreateCommand("""
            SELECT count(*),coalesce(sum(size),0),count(*) FILTER(WHERE status IN ('withdrawn','rejected','removed','revoked')
            AND changed<now()-interval '30 days') FROM gp_market.packages WHERE purged IS NULL
            """);
        await using var r=await cmd.ExecuteReaderAsync();
        await r.ReadAsync();
        return Results.Ok(new{count=r.GetInt64(0),bytes=r.GetInt64(1),eligible=r.GetInt64(2),external=objects!=null});
    }
    async Task<IResult> Cleanup(HttpContext c)
    {
        if(await Actor(c,"admin") is not Guid actor)return Results.StatusCode(403);
        await using var con=await db.OpenConnectionAsync();
        await using var tx=await con.BeginTransactionAsync();
        await using var cmd=MarketCommand(con,"""
            SELECT ticket,external_blob FROM gp_market.packages WHERE purged IS NULL
              AND status IN ('withdrawn','rejected','removed','revoked') AND changed<now()-interval '30 days'
              ORDER BY changed LIMIT 50 FOR UPDATE SKIP LOCKED
            """);
        List<(Guid Ticket,bool External)> candidates=[];
        await using(var rows=await cmd.ExecuteReaderAsync())
            while(await rows.ReadAsync())candidates.Add((rows.GetGuid(0),rows.GetBoolean(1)));
        int count=0;
        foreach(var (ticket,external) in candidates)
        {
            if(external&&objects==null)continue;
            await using var purge=MarketCommand(con,"SELECT gp_market.retire($1)",ticket);
            if(await purge.ExecuteScalarAsync() is not true)continue;
            if(external)objects!.Delete(ticket);
            await using var log=MarketCommand(con,"""
                INSERT INTO gp_market.history(ticket,actor,action,reason)
                SELECT ticket,$2,status,'历史包体已清理' FROM gp_market.packages WHERE ticket=$1
                """,ticket,actor);
            await log.ExecuteNonQueryAsync();
            count++;
        }
        await tx.CommitAsync();
        return Results.Ok(new{count});
    }
}
