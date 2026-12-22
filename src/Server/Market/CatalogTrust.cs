using GamePilot.Core.Marketplace;
using System.Security.Cryptography;
using System.Text.Json;

namespace GamePilot.Server;

internal sealed partial class AccountAccess
{
    CatalogSigner? catalogSigner;
    static readonly JsonSerializerOptions Web=new(JsonSerializerDefaults.Web);
    async Task<IResult> SignedCatalog(Guid challenge)
    {
        if(catalogSigner==null)return Results.StatusCode(503);
        if(challenge==Guid.Empty)return Results.BadRequest();
        await using var con=await db.OpenConnectionAsync();
        await using var tx=await con.BeginTransactionAsync();
        await using var gate=MarketCommand(con,"SELECT pg_advisory_xact_lock(71358405)");
        await gate.ExecuteNonQueryAsync();
        await using var cmd=MarketCommand(con,"""
            SELECT nextval('gp_market.catalog_serial');
            SELECT p.ticket,p.info,p.fingerprint,p.digest,p.sha,p.size
            FROM gp_market.packages p JOIN gp_market.developers d ON d.code=p.developer
            JOIN gp_identity.accounts a ON a.subject=d.subject
            WHERE p.status='published' AND a.enabled ORDER BY p.ticket;
            SELECT fingerprint FROM gp_market.revocations;
            SELECT developer,previous,successor,issued FROM gp_market.rotations ORDER BY recorded;
            """);
        List<CatalogItem> items=[];
        List<string> revoked=[];
        List<Rotation> rotations=[];
        long seq;
        await using(var rows=await cmd.ExecuteReaderAsync())
        {
            await rows.ReadAsync();
            seq=rows.GetInt64(0);
            await rows.NextResultAsync();
            while(await rows.ReadAsync())items.Add(new(rows.GetGuid(0),JsonSerializer.Deserialize<CatalogInfo>(rows.GetString(1),Web)!,
                rows.GetString(2),rows.GetString(3),rows.GetString(4),rows.GetInt32(5)));
            await rows.NextResultAsync();
            while(await rows.ReadAsync())revoked.Add(rows.GetString(0));
            await rows.NextResultAsync();
            while(await rows.ReadAsync())rotations.Add(new(rows.GetGuid(0),rows.GetString(1),rows.GetString(2),rows.GetDateTime(3)));
        }
        await tx.CommitAsync();
        return Results.Ok(catalogSigner.Sign(new(seq,challenge,DateTimeOffset.UtcNow,items.ToArray(),revoked.ToArray(),rotations.ToArray())));
    }

    async Task<IResult> Rotate(HttpContext c,KeyTransfer body)
    {
        if(await Actor(c,"player") is not Guid actor)return Results.StatusCode(403);
        Rotation claim;
        try{claim=body.Verify();}
        catch(Exception e) when(e is InvalidDataException or CryptographicException or JsonException or ArgumentException){return Results.BadRequest();}
        await using var con=await db.OpenConnectionAsync();
        await using var tx=await con.BeginTransactionAsync();
        await using var gate=MarketCommand(con,"SELECT pg_advisory_xact_lock(71358405)");
        await gate.ExecuteNonQueryAsync();
        await using var insert=MarketCommand(con,"""
            INSERT INTO gp_market.rotations(developer,previous,successor,issued,proof)
            SELECT $1,$2,$3,$4,CAST($5 AS jsonb)
            WHERE EXISTS(SELECT FROM gp_market.developers WHERE subject=$6 AND code=$1)
              AND (EXISTS(SELECT FROM gp_market.packages WHERE developer=$1 AND fingerprint=$2)
                OR EXISTS(SELECT FROM gp_market.rotations WHERE developer=$1 AND successor=$2))
              AND NOT EXISTS(SELECT FROM gp_market.packages WHERE fingerprint=$3 OR (fingerprint=$2 AND status='pending'))
              AND NOT EXISTS(SELECT FROM gp_market.rotations WHERE previous IN ($2,$3) OR successor=$3)
              AND NOT EXISTS(SELECT FROM gp_market.revocations WHERE fingerprint IN ($2,$3))
            """,claim.Developer,claim.Previous,claim.Next,claim.Issued.ToUniversalTime(),JsonSerializer.Serialize(body,Web),actor);
        if(await insert.ExecuteNonQueryAsync()!=1)return Results.Conflict();
        await using var move=MarketCommand(con,"UPDATE gp_market.reservations SET fingerprint=$1 WHERE fingerprint=$2",claim.Next,claim.Previous);
        await move.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return Results.NoContent();
    }
}
