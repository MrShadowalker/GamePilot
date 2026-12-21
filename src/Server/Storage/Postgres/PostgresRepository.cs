using GamePilot.Core.Analytics;
using Npgsql;
using NpgsqlTypes;
using System.Text.Json;

namespace GamePilot.Server;

internal sealed class PostgresRepository(NpgsqlDataSource db) : IUsageRepository
{
    static readonly string OverviewSql=Schema.Sql("Overview.sql");
    // Persistent bit positions in schema v2. Never reinterpret old rows after an enum edit.
    static readonly string[] Keys=["library.launch","guide.read","hud.save","hud.visible",
        "plugin.enable","capture.ready","training.read","backup.manual"];
    static PostgresRepository()
    {
        if(!Keys.SequenceEqual(UsageKeys.All)) throw new InvalidOperationException("Migrate feature masks first");
    }
    readonly SemaphoreSlim maintenance=new(1,1);
    volatile int pruned=-1;

    public async ValueTask PruneAsync(DateOnly today,CancellationToken token)
    {
        if(pruned==today.DayNumber) return;
        await maintenance.WaitAsync(token);
        try
        {
            if(pruned==today.DayNumber) return;
            await using var cmd=db.CreateCommand("DELETE FROM gamepilot.snapshots WHERE day<$1");
            cmd.Parameters.AddWithValue(today.AddDays(-29));
            await cmd.ExecuteNonQueryAsync(token);
            pruned=today.DayNumber;
        }
        finally { maintenance.Release(); }
    }

    public async ValueTask<string> SaveAsync(string source,UsageUpload value,DateOnly today,CancellationToken token)
    {
        await PruneAsync(today,token);
        await using var con=await db.OpenConnectionAsync(token);
        await using var tx=await con.BeginTransactionAsync(token);
        var result=await MergeAsync(tx,source,value,token);
        await tx.CommitAsync(token);
        return result;
    }

    internal static async Task<string> MergeAsync(NpgsqlTransaction tx,string source,UsageUpload upload,CancellationToken token)
    {
        var day=upload.Snapshot with { Items=upload.Snapshot.Items.OrderBy(x=>x.Key,StringComparer.Ordinal).ToArray() };
        short Mask(Func<UsageItem,bool> include)=>(short)day.Items.Where(include).Sum(i=>1<<Array.IndexOf(Keys,i.Key));
        var payload=JsonSerializer.Serialize(upload with {Snapshot=day});
        // The conditional upsert retains the row lock until our classification query completes.
        await using var cmd=new NpgsqlCommand("""
            INSERT INTO gamepilot.snapshots AS s
              (source,day,installation,revision,version,eligible,attempted,succeeded,failed,payload)
            VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10)
            ON CONFLICT (source,day,installation) DO UPDATE SET
              revision=excluded.revision,version=excluded.version,eligible=excluded.eligible,
              attempted=excluded.attempted,succeeded=excluded.succeeded,failed=excluded.failed,payload=excluded.payload
            WHERE s.revision<excluded.revision RETURNING revision
            """,tx.Connection,tx);
        cmd.Parameters.AddWithValue(source);
        cmd.Parameters.AddWithValue(day.Day);
        cmd.Parameters.AddWithValue(upload.Installation);
        cmd.Parameters.AddWithValue(upload.Revision);
        cmd.Parameters.AddWithValue(upload.Version);
        cmd.Parameters.AddWithValue(Mask(x=>x.Eligible));
        cmd.Parameters.AddWithValue(Mask(x=>x.Attempted));
        cmd.Parameters.AddWithValue(Mask(x=>x.Succeeded));
        cmd.Parameters.AddWithValue(Mask(x=>x.Failures!=0));
        cmd.Parameters.AddWithValue(NpgsqlDbType.Jsonb,payload);
        if(await cmd.ExecuteScalarAsync(token)!=null) return "saved";
        cmd.CommandText="""
            SELECT CASE WHEN revision>$4 THEN 'stale' WHEN payload=$5 THEN 'duplicate' ELSE 'conflict' END
            FROM gamepilot.snapshots WHERE source=$1 AND day=$2 AND installation=$3
            """;
        while(cmd.Parameters.Count>4) cmd.Parameters.RemoveAt(cmd.Parameters.Count-1);
        cmd.Parameters.AddWithValue(NpgsqlDbType.Jsonb,payload);
        return (string?)await cmd.ExecuteScalarAsync(token) ?? throw new InvalidDataException();
    }

    public async ValueTask<object> OverviewAsync(string source,DateOnly today,int days,string? version,CancellationToken token)
    {
        await PruneAsync(today,token);
        await using var cmd=db.CreateCommand(OverviewSql);
        cmd.Parameters.AddWithValue(source);
        cmd.Parameters.AddWithValue(today.AddDays(1-days));
        cmd.Parameters.AddWithValue(today);
        cmd.Parameters.AddWithValue(NpgsqlDbType.Text,(object?)version??DBNull.Value);
        cmd.Parameters.AddWithValue(Keys);
        var json=(string?)await cmd.ExecuteScalarAsync(token) ?? throw new InvalidDataException();
        return JsonSerializer.Deserialize<JsonElement>(json);
    }
}
