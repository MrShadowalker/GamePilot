using Microsoft.Data.Sqlite;

namespace GamePilot.Core.Analytics;

internal sealed class UsageStore(string root)
{
    readonly string consent=Path.Combine(root,"usage-local-v1.optin");
    readonly string file=Path.Combine(root,"usage.sqlite");
    public bool Consented=>File.Exists(consent) && File.ReadAllText(consent)=="local-only-v1";
    public void Grant()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(consent,"local-only-v1");
    }
    public void Revoke() { if(Directory.Exists(root)) File.Delete(consent); }
    public void Purge()
    {
        lock(this)
        {
            if(!Directory.Exists(root)) return;
            foreach(string suffix in new[]{"","-journal","-shm","-wal"}) File.Delete(file+suffix);
        }
    }
    SqliteConnection Open()
    {
        LocalStore.InitializeProvider();
        var db=new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource=file,Pooling=false,DefaultTimeout=1
        }.ToString());
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    public void Prune(int today)
    {
        lock(this)
        {
            if(!File.Exists(file)) return;
            Merge([],today);
        }
    }
    public void Merge(Dictionary<(int Day,Feature Feature),int> batch,int today)
    {
        lock(this)
        {
            using var db=Open();
            using var tx=db.BeginTransaction();
            using var cmd=db.CreateCommand();
            cmd.Transaction=tx;
            cmd.CommandText="""
                CREATE TABLE IF NOT EXISTS daily(day INTEGER, feature TEXT, flags INTEGER, PRIMARY KEY(day,feature));
                DELETE FROM daily WHERE day<$first OR day>$last;
                """;
            cmd.Parameters.AddWithValue("$first",today-29);
            cmd.Parameters.AddWithValue("$last",today);
            cmd.ExecuteNonQuery();
            cmd.Parameters.Clear();
            cmd.CommandText="""
                INSERT INTO daily VALUES($day,$key,$flags)
                ON CONFLICT(day,feature) DO UPDATE SET flags=daily.flags | excluded.flags
                """;
            foreach(var ((day,f),flags) in batch)
            {
                if(day<today-29 || day>today) continue;
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("$day",day);
                cmd.Parameters.AddWithValue("$key",Usage.Key(f));
                cmd.Parameters.AddWithValue("$flags",flags);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }
    public UsageDay[] Read(int today)
    {
        lock(this)
        {
            if(!File.Exists(file)) return [];
            Prune(today);
            using var db=Open();
            using var cmd=db.CreateCommand();
            cmd.CommandText="SELECT day,feature,flags FROM daily ORDER BY day DESC,feature";
            using var rows=cmd.ExecuteReader();
            var days=new Dictionary<int,List<UsageItem>>();
            var keys=Enum.GetValues<Feature>().Select(Usage.Key).ToHashSet();
            while(rows.Read())
            {
                var key=rows.GetString(1);
                if(!keys.Contains(key)) continue;
                int day=rows.GetInt32(0), flags=rows.GetInt32(2);
                if(!days.TryGetValue(day,out var items)) days[day]=items=[];
                items.Add(new(key,true,(flags&2)!=0,(flags&4)!=0,(Failure)((flags>>3)&63)));
            }
            return days.Select(d=>new UsageDay(DateOnly.FromDayNumber(d.Key),d.Value.ToArray())).ToArray();
        }
    }
}
