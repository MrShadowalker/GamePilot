using GamePilot.Core;
using GamePilot.Core.Marketplace;
using System.Security.Cryptography;
using System.Text.Json;

namespace GamePilot.Server;
internal sealed partial class AccountAccess
{
    static AuditReceipt? VerifyReceipt(SignedDocument document)
    {
        if(DatabaseTools.Env("GP_REVIEW_PIN") is not {Length:64} pin)return null;
        try
        {
            var receipt=document.Read<AuditReceipt>("audit",pin);
            return receipt.Fingerprint!=pin && receipt.Host==ReleaseFeed.Current.ToString() &&
                receipt.At>DateTimeOffset.UtcNow.AddDays(-7)&&receipt.At<DateTimeOffset.UtcNow.AddMinutes(2)?receipt:null;
        }
        catch(Exception e) when(e is JsonException or InvalidDataException or CryptographicException or ArgumentException){return null;}
    }
    async Task<IResult> RecordTest(Guid ticket,SignedDocument document,HttpContext c)
    {
        if(await Actor(c,"admin") is not Guid actor)return Results.StatusCode(403);
        var test=VerifyReceipt(document);
        if(test==null||test.Ticket!=ticket)return Results.BadRequest();
        await using var cmd=db.CreateCommand("""
            WITH checked AS (
              UPDATE gp_market.packages SET receipt=CAST($1 AS jsonb),changed=now()
              WHERE ticket=$2 AND sha=$3 AND fingerprint=$4 AND digest=$5 AND status='pending'
              RETURNING ticket)
            INSERT INTO gp_market.history(ticket,actor,action,reason)
            SELECT ticket,$6,'pending',$7 FROM checked
            """);
        foreach(var x in new object[]{JsonSerializer.Serialize(document,Web),ticket,test.Sha,test.Fingerprint,test.Digest,actor,
            test.Passed?"隔离试运行通过":"隔离试运行未通过"})cmd.Parameters.AddWithValue(x);
        return await cmd.ExecuteNonQueryAsync()==1?Results.NoContent():Results.Conflict();
    }
}
