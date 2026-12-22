using GamePilot.Core;
using GamePilot.Core.Marketplace;
using Npgsql;
using System.Security.Cryptography;
using System.Text.Json;

namespace GamePilot.Server;

internal sealed partial class AccountAccess
{
    static NpgsqlCommand MarketCommand(NpgsqlConnection con,string sql,params object[] values)
    {
        var cmd=new NpgsqlCommand(sql,con);
        foreach(var value in values)cmd.Parameters.AddWithValue(value);
        return cmd;
    }

    async Task<IResult> Submit(Guid actor,Plugin plugin,byte[] bytes,PackageInspection checks)
    {
        var m=plugin.Info;
        var proof=plugin.Proof!;
        if(m.PublisherCode is not Guid code||proof.Bundled)return Results.BadRequest();
        await using var con=await db.OpenConnectionAsync();
        await using var tx=await con.BeginTransactionAsync();
        await using var gate=MarketCommand(con,"SELECT pg_advisory_xact_lock(71358405)");
        await gate.ExecuteNonQueryAsync();
        await using var owner=MarketCommand(con,"SELECT EXISTS(SELECT FROM gp_market.developers WHERE subject=$1 AND code=$2)",actor,code);
        if(await owner.ExecuteScalarAsync() is not true)return Results.StatusCode(403);
        await using var check=MarketCommand(con,"""
            SELECT NOT EXISTS(SELECT FROM gp_market.revocations WHERE fingerprint=$1)
              AND NOT EXISTS(SELECT FROM gp_market.rotations WHERE previous=$1 OR (successor=$1 AND developer<>$2))
              AND NOT EXISTS(SELECT FROM gp_market.packages WHERE fingerprint=$1 AND
                (developer<>$2 OR digest=$3 OR info->>'publisher'<>$4))
              AND NOT EXISTS(SELECT FROM gp_market.reservations WHERE lower(plugin)=lower($5) AND
                (fingerprint<>$1 OR plugin<>$5 OR version=$6))
              AND (SELECT count(*) FROM gp_market.packages WHERE developer=$2 AND status='pending')<12
              AND (SELECT count(*) FROM gp_market.packages WHERE developer=$2 AND purged IS NULL)<100
            """,proof.Fingerprint,code,proof.Digest,m.Publisher!,m.Id,m.PluginVersion!);
        if(await check.ExecuteScalarAsync() is not true)return Results.Conflict();
        var ticket=Guid.NewGuid();
        var external=objects!=null;
        var info=JsonSerializer.Serialize(new{m.Id,m.Name,m.Publisher,m.PluginVersion,m.Description,m.ReleaseNotes,
            m.MinHost,m.MaxHostExclusive,m.Permissions,m.Dependencies,m.Domains,m.Api,m.PublisherCode},new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await using var insert=MarketCommand(con,"""
            WITH created AS (INSERT INTO gp_market.packages(ticket,developer,plugin,version,fingerprint,digest,sha,info,payload,checks,size,external_blob)
            VALUES($1,$2,$3,$4,$5,$6,$7,CAST($8 AS jsonb),$9,CAST($11 AS jsonb),$12,$13) RETURNING ticket)
            INSERT INTO gp_market.history(ticket,actor,action,reason) SELECT ticket,$10,'pending','' FROM created
            """,ticket,code,m.Id,m.PluginVersion!,proof.Fingerprint,proof.Digest,Convert.ToHexString(SHA256.HashData(bytes)),info,external?DBNull.Value:bytes,actor,JsonSerializer.Serialize(checks,Web),bytes.Length,external);
        await insert.ExecuteNonQueryAsync();
        if(objects!=null)await objects.Put(ticket,bytes);
        await tx.CommitAsync();
        return Results.Ok(new{ticket});
    }

    async Task<IResult> DecideMarket(Guid ticket,Decision input,HttpContext c,bool admin)
    {
        if(await Actor(c,admin?"admin":"player") is not Guid actor)return Results.StatusCode(403);
        var reason=input.Reason?.Trim();
        if(reason is not {Length:>=2 and <=400}||reason.Any(char.IsControl))return Results.BadRequest();
        string? target=(admin,input.Action) switch{
            (false,"withdraw")=>"withdrawn",(true,"approve")=>"published",(true,"reject")=>"rejected",
            (true,"remove")=>"removed",(true,"revoke")=>"revoked",_=>null};
        if(target==null)return Results.StatusCode(403);
        await using var con=await db.OpenConnectionAsync();
        await using var tx=await con.BeginTransactionAsync();
        await using var gate=MarketCommand(con,"SELECT pg_advisory_xact_lock(71358405)");
        await gate.ExecuteNonQueryAsync();
        await using var item=MarketCommand(con,"""
            SELECT p.fingerprint,p.status,p.plugin,p.version,d.subject,a.enabled,p.checks,p.receipt,p.sha,p.digest
            FROM gp_market.packages p JOIN gp_market.developers d ON d.code=p.developer
            JOIN gp_identity.accounts a ON a.subject=d.subject WHERE p.ticket=$1 FOR UPDATE OF p
            """,ticket);
        string key,status,id,version;
        await using(var row=await item.ExecuteReaderAsync())
        {
            if(!await row.ReadAsync()||(!admin && row.GetGuid(4)!=actor))return Results.NotFound();
            if(target=="published" && (!row.GetBoolean(5)||row.GetGuid(4)==actor))return Results.Conflict();
            if(target=="published")
            {
                if(row.IsDBNull(6)||row.IsDBNull(7)||catalogSigner==null||
                    JsonSerializer.Deserialize<PackageInspection>(row.GetString(6),Web)?.Passed!=true||
                    VerifyReceipt(JsonSerializer.Deserialize<SignedDocument>(row.GetString(7),Web)!) is not {Passed:true} test||
                    test.Ticket!=ticket||test.Fingerprint!=row.GetString(0)||test.Sha!=row.GetString(8)||test.Digest!=row.GetString(9))
                    return Results.Conflict();
            }
            key=row.GetString(0);status=row.GetString(1);id=row.GetString(2);version=row.GetString(3);
        }
        if(target=="revoked")
        {
            await using var revoke=MarketCommand(con,"INSERT INTO gp_market.revocations(fingerprint) VALUES($1) ON CONFLICT DO NOTHING",key);
            if(await revoke.ExecuteNonQueryAsync()!=1)return Results.Conflict();
        }
        else if(status!=(target=="removed"?"published":"pending"))return Results.Conflict();
        if(target=="published")
        {
            await using var conflict=MarketCommand(con,"""
                SELECT EXISTS(SELECT FROM gp_market.reservations WHERE lower(plugin)=lower($1)
                  AND (plugin<>$1 OR fingerprint<>$2 OR version=$3))
                  OR EXISTS(SELECT FROM gp_market.revocations WHERE fingerprint=$2)
                """,id,key,version);
            if(await conflict.ExecuteScalarAsync() is true)return Results.Conflict();
            await using var reserve=MarketCommand(con,"INSERT INTO gp_market.reservations(plugin,version,fingerprint) VALUES($1,$2,$3)",id,version,key);
            await reserve.ExecuteNonQueryAsync();
        }
        await using var update=MarketCommand(con,"""
            WITH changed AS (
              UPDATE gp_market.packages SET status=$1,changed=clock_timestamp()
              WHERE ticket=$2 OR ($1='revoked' AND fingerprint=$3 AND status IN ('published','pending'))
              RETURNING ticket)
            INSERT INTO gp_market.history(ticket,actor,action,reason)
              SELECT ticket,$4,$1,$5 FROM changed
            """,target,ticket,key,actor,reason);
        await update.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return Results.NoContent();
    }
}
