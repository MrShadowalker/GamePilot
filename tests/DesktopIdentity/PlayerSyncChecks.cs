using GamePilot;
using GamePilot.Core.Players;
using GamePilot.Sdk;
using System.Net;
using System.Net.Http;

static class PlayerSyncChecks
{
    public static async Task Run(DesktopAccount left,DesktopAccount right,DesktopAccount other,Action<bool,string> check)
    {
        var initial=await left.PullOptions("Break");
        var created=(await left.PushOptions("Break",initial with{Alias=Guid.NewGuid(),Values=new(){{"work","45"},{"rest","5"}}}))!;
        var loaded=await right.PullOptions("Break");
        check(loaded.Revision==1 && loaded.Alias==created.Alias && loaded.Alias!=left.Current!.Subject &&
            loaded.Values["work"]=="45","two devices share scoped player and selected options");
        var another=(await left.PushOptions("Session",initial))!;
        var isolated=(await other.PushOptions("Break",initial))!;
        check(another.Alias!=created.Alias && isolated.Alias!=created.Alias && isolated.Values.Count==0,
            "plugin and account identities isolated");
        await left.PushOptions("Break",created with{Values=new(){{"work","25"},{"rest","5"}}});
        var draft=loaded with{Values=new(){{"work","45"},{"rest","10"}}};
        var merged=await PlayerSync.Commit(loaded,draft,d=>right.PushOptions("Break",d),()=>right.PullOptions("Break"),
            PlayerMerge.Preferences,(_,_,_)=>throw new Exception("independent edits conflict"));
        check(merged?.Revision==3 && merged.Values["work"]=="25" && merged.Values["rest"]=="10",
            "automatic per-key merge via real API");
        var cancel=await PlayerSync.Commit(loaded,loaded with{Values=new(){{"work","60"},{"rest","5"}}},
            d=>right.PushOptions("Break",d),()=>right.PullOptions("Break"),PlayerMerge.Preferences,(_,_,_)=>null);
        check(cancel==null && (await left.PullOptions("Break")).Revision==3,"cancel conflict leaves server unchanged");
        try{await left.PushOptions("Break",created with{Values=new(){{"work","invalid value"}}});throw new Exception();}
        catch(HttpRequestException ex) when(ex.StatusCode==HttpStatusCode.BadRequest){check(true,"invalid option rejected");}
    }

    public static async Task Profile(DesktopAccount left,DesktopAccount right,Action<bool,string> check)
    {
        var original=left.Profile!;
        await right.PushProfile(right.Profile! with{Nickname="新名字"});
        var pixels=new byte[4800];
        var saved=await PlayerSync.Commit(original,original with{Avatar=pixels},
            async candidate=>await left.PushProfile(candidate)?left.Profile:null,()=>Task.FromResult(left.Profile!),
            PlayerMerge.Profile,(_,_,_)=>throw new Exception("independent edits conflict"));
        check(saved?.Nickname=="新名字" && saved.Avatar!.SequenceEqual(pixels),"automatic nickname and avatar merge via real API");
        var mixed=PlayerMerge.Profile(original,original with{Nickname="甲",Goal="新目标"},
            original with{Nickname="乙",DriverName="另一个名称"},key=>false);
        check(mixed.Conflicts.SequenceEqual(["nickname"]) && mixed.Value is {Nickname:"乙",Goal:"新目标",DriverName:"另一个名称"},
            "only conflicting field requires choice");
        var deleted=PlayerMerge.Profile(original,original with{DriverName=null,Goal=null},original with{Goal="更改目标"});
        check(deleted.Conflicts.SequenceEqual(["driver"]),"deletion versus modification stays explicit");
        await right.PullProfile();
    }
}
