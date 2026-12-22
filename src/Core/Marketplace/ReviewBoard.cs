using Microsoft.Data.Sqlite;

namespace GamePilot.Core.Marketplace;

public enum ReviewAction { Apply, Admit, Decline, Submit, Approve, Reject, RevokeRelease, RevokeKey }
public record ReviewEvent(string Key,string Publisher,string Id,string Version,string Digest,ReviewAction Action,
    string Reason,DateTimeOffset At);
public record ReviewStatus(ReviewAction? Developer,ReviewAction? Release,string? Block)
{
    public bool Allowed=>Block==null;
}

// Local operator decisions are separate from preferences and their backup/restore cycle.
public sealed partial class ReviewBoard
{
    readonly string connection;
    readonly object gate=new();
    ReviewEvent[] log;
    public ReviewBoard(string directory)
    {
        LocalStore.InitializeProvider();
        Directory.CreateDirectory(directory);
        connection=new SqliteConnectionStringBuilder{
            DataSource=Path.Combine(directory,"review.db"),Pooling=false
        }.ToString();
        using var db=Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="""
            CREATE TABLE IF NOT EXISTS decisions(
              seq INTEGER PRIMARY KEY, fingerprint TEXT NOT NULL, publisher TEXT NOT NULL,
              plugin TEXT NOT NULL, version TEXT NOT NULL, digest TEXT NOT NULL,
              decision TEXT NOT NULL, reason TEXT NOT NULL, stamp TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
        log=Read(db,null);
        ReadPolicy(db);
    }
    SqliteConnection Open(){var db=new SqliteConnection(connection);db.Open();return db;}
    static ReviewEvent[] Read(SqliteConnection db,SqliteTransaction? tx)
    {
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="SELECT fingerprint,publisher,plugin,version,digest,decision,reason,stamp FROM decisions ORDER BY seq";
        using var reader=cmd.ExecuteReader();
        List<ReviewEvent> result=[];
        while(reader.Read())result.Add(new(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),
            reader.GetString(4),Enum.Parse<ReviewAction>(reader.GetString(5)),reader.GetString(6),reader.GetDateTimeOffset(7)));
        return result.ToArray();
    }

    public IReadOnlyList<ReviewEvent> History(string key)
    {
        lock(gate)return log.Where(x=>x.Key==key).Reverse().ToList();
    }
    static bool DeveloperAction(ReviewAction a)=>a is ReviewAction.Apply or ReviewAction.Admit or ReviewAction.Decline or ReviewAction.RevokeKey;
    public ReviewStatus Status(MarketRelease release)
    {
        lock(gate)return Evaluate(log,release);
    }
    ReviewStatus Evaluate(ReviewEvent[] events,MarketRelease r)
    {
        if(r.Proof.Bundled)return new(null,null,null);
        var key=r.Proof.Fingerprint;
        if(remoteKeys.Contains(key))return new(ReviewAction.RevokeKey,null,"平台已吊销该发布者公钥");
        var developer=events.LastOrDefault(e=>e.Key==key && DeveloperAction(e.Action));
        var package=events.LastOrDefault(e=>e.Key==key && e.Id==r.Info.Id && e.Digest==r.Proof.Digest && !DeveloperAction(e.Action));
        var owner=events.FirstOrDefault(e=>e.Action==ReviewAction.Approve && e.Id.Equals(r.Info.Id,StringComparison.OrdinalIgnoreCase));
        var block=developer?.Action switch{
            ReviewAction.RevokeKey=>"发布者公钥已吊销",
            _ when package?.Action==ReviewAction.RevokeRelease=>"该包签名已吊销",
            ReviewAction.Decline=>"入驻已驳回",
            ReviewAction.Apply=>"入驻待确认",
            null=>"未申请本机入驻",
            _ when developer.Publisher!=r.Info.Publisher=>"发布者名称与入驻记录不符",
            _ when owner!=null && ((owner.Key!=key&&!Successor(owner.Key,r))||owner.Id!=r.Info.Id)=>"插件标识已被其他发布者或不同大小写占用",
            _ when package?.Action==ReviewAction.Approve=>null,
            _ when package?.Action==ReviewAction.Reject=>"版本审核未通过",
            _ when package?.Action==ReviewAction.Submit=>"版本待审核",
            _=>"版本未送审"
        };
        return new(developer?.Action,package?.Action,block);
    }

    public void Decide(MarketRelease r,ReviewAction action,string reason)
    {
        reason=reason.Trim();
        if(r.Proof.Bundled||reason.Length is <2 or >240||reason.Any(char.IsControl))
            throw new InvalidDataException("仅限第三方插件，需填写 2 至 240 字的单行依据");
        lock(gate)
        {
            using var db=Open();
            using var tx=db.BeginTransaction(deferred:false);
            var entries=Read(db,tx);
            var state=Evaluate(entries,r);
            if(remoteKeys.Contains(r.Proof.Fingerprint))throw new InvalidDataException("平台已吊销公钥");
            var last=entries.LastOrDefault(e=>e.Key==r.Proof.Fingerprint && DeveloperAction(e.Action));
            var valid=action switch{
                ReviewAction.Apply=>state.Developer is null or ReviewAction.Decline,
                ReviewAction.Admit or ReviewAction.Decline=>state.Developer==ReviewAction.Apply && last?.Publisher==r.Info.Publisher,
                ReviewAction.Submit=>state.Developer==ReviewAction.Admit && last?.Publisher==r.Info.Publisher &&
                    state.Release is null or ReviewAction.Reject,
                ReviewAction.Approve or ReviewAction.Reject=>state.Developer==ReviewAction.Admit &&
                    last?.Publisher==r.Info.Publisher && state.Release==ReviewAction.Submit,
                ReviewAction.RevokeKey=>state.Developer!=ReviewAction.RevokeKey,
                ReviewAction.RevokeRelease=>state.Developer!=ReviewAction.RevokeKey && state.Release!=ReviewAction.RevokeRelease,
                _=>false
            };
            if(!valid)throw new InvalidDataException("当前审核状态不允许此操作");
            var entry=new ReviewEvent(r.Proof.Fingerprint,r.Info.Publisher!,r.Info.Id,r.Info.PluginVersion!,r.Proof.Digest,action,reason,DateTimeOffset.UtcNow);
            ReviewEvent[] next=[..entries,entry];
            if(action==ReviewAction.Approve)
            {
                var check=Evaluate(next,r);
                if(!check.Allowed)throw new InvalidDataException(check.Block);
                if(entries.Any(e=>e.Action==ReviewAction.Approve && e.Id==entry.Id && e.Version==entry.Version && e.Digest!=entry.Digest))
                    throw new InvalidDataException("同版本已批准其他内容，请递增版本号");
            }
            using var cmd=db.CreateCommand();
            cmd.Transaction=tx;
            cmd.CommandText="INSERT INTO decisions(fingerprint,publisher,plugin,version,digest,decision,reason,stamp) VALUES($k,$p,$i,$v,$d,$a,$r,$t)";
            cmd.Parameters.AddWithValue("$k",entry.Key);
            cmd.Parameters.AddWithValue("$p",entry.Publisher);
            cmd.Parameters.AddWithValue("$i",entry.Id);
            cmd.Parameters.AddWithValue("$v",entry.Version);
            cmd.Parameters.AddWithValue("$d",entry.Digest);
            cmd.Parameters.AddWithValue("$a",entry.Action.ToString());
            cmd.Parameters.AddWithValue("$r",reason);
            cmd.Parameters.AddWithValue("$t",entry.At);
            cmd.ExecuteNonQuery();
            tx.Commit();
            log=next;
        }
    }
}
