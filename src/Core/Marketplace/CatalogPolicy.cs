using Microsoft.Data.Sqlite;

namespace GamePilot.Core.Marketplace;

public sealed partial class ReviewBoard
{
    readonly HashSet<string> remoteKeys=[];
    readonly Dictionary<string,(string Next,Guid Code)> successors=new();
    long serial;
    string? authority;
    void ReadPolicy(SqliteConnection db)
    {
        using var cmd=db.CreateCommand();
        cmd.CommandText="""
            CREATE TABLE IF NOT EXISTS catalog_state(id INTEGER PRIMARY KEY CHECK(id=1),pin TEXT,serial INTEGER);
            CREATE TABLE IF NOT EXISTS revoked_keys(key TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS key_moves(old TEXT PRIMARY KEY,new TEXT,code TEXT);
            """;
        cmd.ExecuteNonQuery();
        cmd.CommandText="SELECT pin,serial FROM catalog_state;SELECT key FROM revoked_keys;SELECT old,new,code FROM key_moves";
        using var rows=cmd.ExecuteReader();
        if(rows.Read()){authority=rows.GetString(0);serial=rows.GetInt64(1);}
        rows.NextResult();
        while(rows.Read())remoteKeys.Add(rows.GetString(0));
        rows.NextResult();
        while(rows.Read())successors[rows.GetString(0)]=(rows.GetString(1),Guid.Parse(rows.GetString(2)));
    }
    public bool Successor(string previous,MarketRelease candidate)
    {
        lock(gate)
        {
            for(int i=0;i<successors.Count && successors.TryGetValue(previous,out var move);i++)
            {
                if(move.Code!=candidate.Info.PublisherCode)return false;
                if(move.Next==candidate.Proof.Fingerprint)return true;
                previous=move.Next;
            }
            return false;
        }
    }
    public CatalogItem[] AcceptCatalog(SignedDocument doc,Guid challenge,string pin)
    {
        var index=doc.Read<CatalogSnapshot>("catalog",pin);
        if(index.Challenge!=challenge||(DateTimeOffset.UtcNow-index.At).Duration()>TimeSpan.FromMinutes(5)||
            index.Revoked==null||index.Rotations==null||index.Items==null||index.Items.Any(x=>x?.Info==null||
            x.Size is <1 or >16*1024*1024||x.Sha is not {Length:64}||!x.Sha.All(char.IsAsciiHexDigit)||
            !Version.TryParse(x.Info.PluginVersion,out _)||x.Ticket==Guid.Empty||index.Revoked.Contains(x.Fingerprint)))
            throw new InvalidDataException("签名目录无效或过期");
        ApplySnapshot(index,pin);
        return index.Items.OrderBy(x=>x.Info.Id).ThenByDescending(x=>Version.Parse(x.Info.PluginVersion)).ToArray();
    }

    void ApplySnapshot(CatalogSnapshot snapshot,string pin)
    {
        lock(gate)
        {
            if((authority!=null&&pin!=authority)||snapshot.Sequence<=serial||
                !remoteKeys.IsSubsetOf(snapshot.Revoked)||successors.Any(kv=>!snapshot.Rotations.Any(r=>
                    r.Previous==kv.Key&&r.Next==kv.Value.Next&&r.Developer==kv.Value.Code)))
                throw new InvalidDataException("目录过旧、身份变化或缺少已有吊销记录");
            using var db=Open();
            using var tx=db.BeginTransaction(deferred:false);
            using var cmd=db.CreateCommand();
            cmd.Transaction=tx;
            cmd.CommandText="""
                INSERT INTO catalog_state VALUES(1,$pin,$seq)
                ON CONFLICT(id) DO UPDATE SET serial=excluded.serial
                WHERE pin=excluded.pin AND serial<excluded.serial
                """;
            cmd.Parameters.AddWithValue("$pin",pin);
            cmd.Parameters.AddWithValue("$seq",snapshot.Sequence);
            if(cmd.ExecuteNonQuery()!=1)throw new InvalidDataException("请重新同步目录");
            foreach(var key in snapshot.Revoked)
            {
                cmd.CommandText="INSERT OR IGNORE INTO revoked_keys VALUES($key)";
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("$key",key);
                cmd.ExecuteNonQuery();
            }
            foreach(var move in snapshot.Rotations)
            {
                cmd.CommandText="INSERT OR IGNORE INTO key_moves VALUES($old,$new,$code)";
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("$old",move.Previous);
                cmd.Parameters.AddWithValue("$new",move.Next);
                cmd.Parameters.AddWithValue("$code",move.Developer.ToString());
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            serial=snapshot.Sequence;
            authority=pin;
            remoteKeys.UnionWith(snapshot.Revoked);
            foreach(var r in snapshot.Rotations)successors[r.Previous]=(r.Next,r.Developer);
        }
    }
}
