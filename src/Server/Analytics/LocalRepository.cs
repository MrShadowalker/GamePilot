using GamePilot.Core.Analytics;
using Microsoft.Data.Sqlite;
using System.Text.Json;
namespace GamePilot.Server;

internal static class Rules
{
    public static bool VersionValid(string? value)=>value is { Length:>=5 and <=24 } &&
        Version.TryParse(value,out var v) && v.Build>=0 && v.ToString()==value;

    public static bool Valid(string source,UsageUpload? upload,DateOnly today,bool importing=false)
    {
        if(source is not ("demo" or "lab") || upload is not { Schema:1,Revision:>0,Snapshot.Items.Count:>=1 and <=8 } ||
           upload.Installation==Guid.Empty || !VersionValid(upload.Version)) return false;
        var day=upload.Snapshot;
        if(day.Day>today || day.Day<today.AddDays(source=="demo" || importing ? -29 : -6)) return false;
        var keys=new HashSet<string>();
        foreach(var item in day.Items)
            if(item==null || !UsageKeys.All.Contains(item.Key) || !keys.Add(item.Key) || !item.Eligible ||
               (uint)item.Failures>63 || (!item.Attempted && (item.Succeeded || item.Failures!=0))) return false;
        return day.Items.Any(i=>i.Attempted);
    }
}

internal sealed class LocalRepository : IUsageRepository
{
    public ValueTask PruneAsync(DateOnly today,CancellationToken token)
    {
        Prune(today);
        return ValueTask.CompletedTask;
    }
    public ValueTask<string> SaveAsync(string source,UsageUpload value,DateOnly today,CancellationToken token)
        =>ValueTask.FromResult(Save(source,value,today));
    public ValueTask<object> OverviewAsync(string source,DateOnly today,int days,string? version,CancellationToken token)
        =>ValueTask.FromResult(Insights.Read(Window(source,today,days),today,days,version));

    readonly string connection;
    readonly object gate=new();
    int lastPrune=-1;
    public LocalRepository(string path)
    {
        connection=new SqliteConnectionStringBuilder {DataSource=path,DefaultTimeout=3}.ToString();
        using var db=Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="""
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS snapshots (
              source TEXT NOT NULL, day INTEGER NOT NULL, installation TEXT NOT NULL,
              revision INTEGER NOT NULL, payload TEXT NOT NULL,
              PRIMARY KEY(source,day,installation));
            """;
        cmd.ExecuteNonQuery();
    }
    SqliteConnection Open()
    {
        var db=new SqliteConnection(connection);
        db.Open();
        return db;
    }
    public void Prune(DateOnly today)
    {
        lock(gate)
        {
            if(lastPrune==today.DayNumber) return;
            using var db=Open();
            using var cmd=db.CreateCommand();
            cmd.CommandText="DELETE FROM snapshots WHERE day < $cutoff";
            cmd.Parameters.AddWithValue("$cutoff",today.DayNumber-29);
            cmd.ExecuteNonQuery();
            lastPrune=today.DayNumber;
        }
    }

    public string Save(string source,UsageUpload value,DateOnly today)
    {
        Prune(today);
        var ordered=value.Snapshot with { Items=value.Snapshot.Items.OrderBy(x=>x.Key,StringComparer.Ordinal).ToArray() };
        string payload=JsonSerializer.Serialize(value with { Snapshot=ordered });
        lock(gate)
        {
            using var db=Open();
            using var tx=db.BeginTransaction();
            using var cmd=db.CreateCommand();
            cmd.Transaction=tx;
            cmd.Parameters.AddWithValue("$source",source);
            cmd.Parameters.AddWithValue("$day",ordered.Day.DayNumber);
            cmd.Parameters.AddWithValue("$id",value.Installation.ToString("N"));
            cmd.CommandText="SELECT revision,payload FROM snapshots WHERE source=$source AND day=$day AND installation=$id";
            using(var row=cmd.ExecuteReader())
            {
                if(row.Read())
                {
                    if(row.GetInt64(0)>value.Revision) return "stale";
                    if(row.GetInt64(0)==value.Revision) return row.GetString(1)==payload ? "duplicate" : "conflict";
                }
            }
            cmd.CommandText="""
                INSERT INTO snapshots VALUES($source,$day,$id,$revision,$payload)
                ON CONFLICT(source,day,installation) DO UPDATE SET revision=excluded.revision,payload=excluded.payload
                """;
            cmd.Parameters.AddWithValue("$revision",value.Revision);
            cmd.Parameters.AddWithValue("$payload",payload);
            cmd.ExecuteNonQuery();
            tx.Commit();
            return "saved";
        }
    }
    public IReadOnlyList<UsageUpload> Window(string source,DateOnly today,int days)
    {
        Prune(today);
        using var db=Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT payload FROM snapshots WHERE source=$source AND day BETWEEN $first AND $last";
        cmd.Parameters.AddWithValue("$source",source);
        cmd.Parameters.AddWithValue("$first",today.DayNumber-days+1);
        cmd.Parameters.AddWithValue("$last",today.DayNumber);
        using var reader=cmd.ExecuteReader();
        var rows=new List<UsageUpload>();
        while(reader.Read()) rows.Add(JsonSerializer.Deserialize<UsageUpload>(reader.GetString(0))!);
        return rows;
    }
}
