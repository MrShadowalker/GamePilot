using GamePilot.Sdk;

namespace GamePilot.Core.Players;

public sealed record Merge<T>(T Value,IReadOnlyList<string> Conflicts);

public static class PlayerMerge
{
    // No timestamps. Resolve only divergent edits; a missing preference is a deletion.
    static T Pick<T>(string key,T before,T local,T remote,List<string> conflicts,Func<string,bool>? keepLocal,
        Func<T,T,bool>? same=null)
    {
        same??=EqualityComparer<T>.Default.Equals;
        if(same(local,before))return remote;
        if(same(remote,before)||same(local,remote))return local;
        conflicts.Add(key);
        return keepLocal?.Invoke(key)==false?remote:local;
    }

    public static Merge<PlayerProfile> Profile(PlayerProfile before,PlayerProfile local,PlayerProfile remote,
        Func<string,bool>? keepLocal=null)
    {
        var conflicts=new List<string>();
        var nick=Pick("nickname",before.Nickname,local.Nickname,remote.Nickname,conflicts,keepLocal);
        var avatar=Pick("avatar",before.Avatar,local.Avatar,remote.Avatar,conflicts,keepLocal,
            (a,b)=>ReferenceEquals(a,b)||a!=null && b!=null && a.AsSpan().SequenceEqual(b));
        string? name,goal;
        if(before.DriverName==null || local.DriverName==null || remote.DriverName==null)
            (name,goal)=Pick("driver",(before.DriverName,before.Goal),(local.DriverName,local.Goal),
                (remote.DriverName,remote.Goal),conflicts,keepLocal);
        else
        {
            name=Pick("driverName",before.DriverName,local.DriverName,remote.DriverName,conflicts,keepLocal);
            goal=Pick("goal",before.Goal,local.Goal,remote.Goal,conflicts,keepLocal);
        }
        return new(new(remote.Revision,nick,avatar,name,goal),conflicts);
    }

    public static Merge<PluginPreferences> Preferences(PluginPreferences before,PluginPreferences local,
        PluginPreferences remote,Func<string,bool>? keepLocal=null)
    {
        var conflicts=new List<string>();
        var values=new Dictionary<string,string>();
        foreach(var key in before.Values.Keys.Union(local.Values.Keys).Union(remote.Values.Keys).Order(StringComparer.Ordinal))
        {
            var value=Pick(key,before.Values.GetValueOrDefault(key),local.Values.GetValueOrDefault(key),
                remote.Values.GetValueOrDefault(key),conflicts,keepLocal);
            if(value!=null)values[key]=value;
        }
        return new(remote with{Values=values},conflicts);
    }
}
