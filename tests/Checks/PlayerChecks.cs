using GamePilot.Core;
using GamePilot.Core.Players;
using GamePilot.Sdk;
using System.Text.Json;

internal static class PlayerChecks
{
    public static async Task Run(string root)
    {
        static void Check(bool ok,string label)
        {
            if(!ok)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        foreach(var genre in new[]{"driving","strategy","simulation","action","rpg"})
        {
            var rule=new CompetitionRule(genre,"ranked","fixed","v1","score","points",
                genre=="driving"?Ranking.LowerWins:Ranking.HigherWins);
            var left=new PerformanceSample(rule,10,SampleQuality.Measured,true);
            var right=left with{Value=20};
            var duel=new LocalDuel(left,right);
            duel.AllowFirst(true);
            Check(duel.Compare()==DuelResult.ConsentRequired,genre+" needs both players");
            duel.AllowSecond(true);
            Check(duel.Compare()==(genre=="driving"?DuelResult.First:DuelResult.Second),genre+" rank direction");
            duel.AllowFirst(false);
            Check(duel.Compare()==DuelResult.ConsentRequired,genre+" withdrawal");
            DuelResult Result(PerformanceSample sample)
            {
                var match=new LocalDuel(left,sample);
                match.AllowFirst(true);match.AllowSecond(true);
                return match.Compare();
            }
            Check(Result(left)==DuelResult.Tie && Result(right with{Complete=false})==DuelResult.Incomplete &&
                Result(right with{Quality=SampleQuality.Partial})==DuelResult.Incomplete &&
                Result(right with{Rule=rule with{Unit="seconds"}})==DuelResult.Incompatible &&
                Result(right with{Rule=rule with{Conditions="custom"}})==DuelResult.Incompatible &&
                Result(right with{Rule=rule with{RulesVersion="v2"}})==DuelResult.Incompatible,genre+" comparable context");
        }

        Plugin Load(string id)
        {
            var dir=Path.Combine(root,id,"bin","Release","net8.0");
            var manifest=JsonSerializer.Deserialize<Manifest>(File.ReadAllText(Path.Combine(dir,"plugin.json")))!;
            Check(CapabilityPlan.Valid(manifest),id+" manifest");
            return new(manifest,Path.Combine(dir,"GamePilot."+id+".exe"));
        }
        var storage=Load("Storage");
        var session=Load("Session");
        var rest=Load("Break");
        using var sessions=new Sessions();
        var access=sessions.Players;
        var games=Enumerable.Range(1,8).Select(i=>new Game(i.ToString(),"Test"+i,"",i,0,i==1)).ToList();
        var before=await Plugins.Run(storage,games,"",default,access);
        Check(before.Metrics.Length==5,"guest sees defaults");
        access.Enable(storage.Info,new(1,Guid.NewGuid(),new(){{"count","3"},{"other","private"}}));
        Check(access.Read(storage.Info with{})==null && access.Read(storage.Info)!.Preferences.Count==1,
            "different manifest and undeclared keys excluded");
        Check((await Plugins.Run(storage,games,"",default,access)).Metrics.Length==3,"real library process uses preferences");
        Check(!CapabilityPlan.Valid(rest.Info with{PlayerOptions=[new("invalid key","bad",["1"])]}),"invalid preference declaration rejected");
        sessions.Sync(games,[session,rest],new());
        string? Time()=>sessions.Data("1","Session")?.Metrics.Last().Value;
        async Task Until(Func<bool> ready)
        {
            for(int i=0;i<80 && !ready();i++)await Task.Delay(100);
            Check(ready(),"stream update");
        }
        await Until(()=>Time()?.Length==5);
        access.Enable(session.Info,new(1,Guid.NewGuid(),new(){{"clock","12h"}}));
        access.Enable(rest.Info,new(1,Guid.NewGuid(),new(){{"work","25"}}));
        await Until(()=>Time()?.Length>5 && sessions.Data("1","Break")?.Metrics[0].Value.StartsWith("24:")==true);
        access.Clear();
        await Until(()=>Time()?.Length==5 && sessions.Data("1","Break")?.Metrics[0].Value.StartsWith("44:")==true);
        Check(sessions.Count==2,"live preferences granted and revoked without restarting sessions");
    }
}
