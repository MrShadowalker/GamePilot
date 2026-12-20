using GamePilot.Core;
using GamePilot.Core.Activity;
using GamePilot.Core.Adapters;
using GamePilot.Sdk;

static class HudChecks
{
    public static void Run(string dir,Action<bool,string> check)
    {
        Game GameFor(string id)=>new(id,"Test","",0,0);
        var rally=GameFor("690790");
        var wrc=DrivingSource.Wrc.Entry;
        var forza=DrivingSource.Horizon.Entry;
        var sim=GameFor("427520");
        check(HudPlan.Allows(wrc,"赛段距离",true) && HudPlan.Allows(rally,"赛段距离",true),"rally stage position");
        check(HudPlan.Allows(forza,"车速",true) && !HudPlan.Allows(forza,"赛段距离",true),"FH5 no stage field");
        check(!HudPlan.Allows(forza,"制动",false) && !HudPlan.Allows(GameFor("244210"),"车速",true),"unsupported feed has no telemetry");
        check(HudPlan.Allows(sim,"近七日",false) && !HudPlan.Allows(sim,"油门",true) && !HudPlan.Allows(GameFor("unknown"),"转向",true),"genre and unknown fallback");
        var raceLayout=HudPlan.Recommend(forza,new(),["时长","油门","车速","制动","转向"]);
        var simLayout=HudPlan.Recommend(sim,new(),["时间","今日","近七日","时长"]);
        check(simLayout.Weekly && !Widgets.Visible(simLayout,"车速") && !Widgets.Visible(raceLayout,"赛段距离") &&
            Widgets.Visible(raceLayout,"车速"),"recommended presets respect supported channels");
        check(!HudPlan.Recommend(GameFor("292030"),new(),["累计","时长"]).AchievementProgress &&
            HudPlan.Recommend(GameFor("292030"),new(),["累计","时长","成就"]).AchievementProgress,"only use available achievement counts");
        var prefs=new Preferences();
        var layout=HudPlan.Copy(prefs.Hud);
        prefs.For(sim.Id).Layout=layout;
        layout.Scale=125;
        Widgets.Toggle(layout,"近七日"); Widgets.Toggle(layout,"游戏");
        var order=Widgets.Order(layout).Where(n=>n!="成就" && HudPlan.Allows(sim,n,false)).ToList();
        Widgets.Shift(layout,"今日场次",-1,order);
        check(Widgets.Order(layout).IndexOf("今日场次")<Widgets.Order(layout).IndexOf("日期"),"move across filtered widgets");
        var file=Path.Combine(dir,"hud-layout.json");
        prefs.Save(file);
        var loaded=Preferences.Load(file);
        check(HudPlan.Layout(loaded,sim).Weekly && HudPlan.Layout(loaded,sim).Scale==125 &&
            HudPlan.Layout(loaded,rally).Scale==100 && loaded.Hud.Hidden.Contains("游戏"),"independent HUD profiles persist");
        loaded.For(sim.Id).Layout=null;
        check(!HudPlan.Layout(loaded,sim).Weekly && !Detect.Show(rally,loaded),"restore inherited layout and DR2 default hidden");

        File.WriteAllText(file,"""
        [{"start":1,"id":"b","time":70,"distance":500,"complete":true,"stage":"route","context":"dry"},
         {"start":2,"id":"a","time":69,"distance":500,"complete":true,"stage":"route","context":"dry"},
         {"start":3,"id":"b","time":65,"distance":500,"complete":true,"stage":"route","context":"dry","turns":[{"d":123,"brake":25}]}]
        """);
        var runs=TrainingRun.Load(file);
        var book=new DriverBook();
        check(runs[0].Start==3 && runs[0].Turns?.Single().Brake==25 && runs[0].Previous(runs,book)?.Start==1,"in-app report order and same driver");
        check((runs[0] with { Context=null }).Previous(runs,book)==null &&
            (runs[0] with { Complete=false }).Previous(runs,book)==null,"no unsupported benchmark");
        File.WriteAllText(file,"[null]");
        bool failed=false;
        try {TrainingRun.Load(file);} catch(InvalidDataException) {failed=true;}
        check(failed,"invalid report handled");
    }
}
