using GamePilot.Core.Adapters;
using GamePilot.Sdk;
namespace GamePilot.Core;

// Genre is descriptive. Only an actual source grants telemetry fields.
public static class HudPlan
{
    public static string Genre(Game g)
    {
        if (Detect.Rally(g) || DrivingSource.For(g)==DrivingSource.Wrc) return "拉力赛";
        if (DrivingSource.For(g)==DrivingSource.Horizon) return "开放世界竞速";
        return g.Id switch
        {
            "244210" or "3058630" or "805550" or "1293830" or "1551360" or "378860" or "1222680" or "1846380" => "赛车",
            "227300" or "270880" => "模拟驾驶",
            "323190" or "1601580" or "413150" or "427520" or "1366540" or "255710" or "294100" or "526870" => "模拟经营",
            "8930" or "289070" or "1466860" or "813780" or "281990" => "策略",
            "219740" or "322330" or "892970" or "264710" => "生存",
            "728880" or "1243830" or "1426210" => "合作",
            "1145360" or "1794680" or "367520" or "1145350" or "588650" => "动作闯关",
            "292030" or "1091500" or "1245620" or "1086940" or "489830" => "角色扮演",
            "1340990" or "4115450" or "1174180" or "3321460" or "2215430" or "1593500" or "814380" => "动作冒险",
            _ => "通用"
        };
    }

    public static bool Allows(Game? g,string name,bool telemetry)
    {
        if (name is "车速" or "油门" or "制动" or "转向" or "赛段距离")
            return g!=null && telemetry && DrivingSource.Supports(g) &&
                (name!="赛段距离" || Detect.Rally(g) || DrivingSource.For(g)==DrivingSource.Wrc);
        if (name=="成就") return g!=null && !g.Local && uint.TryParse(g.Id,out _);
        if (name=="近七日") return g!=null && Genre(g) is "策略" or "模拟经营" or "生存" or "角色扮演";
        if (name=="今日场次") return g!=null && Genre(g)!="通用";
        return true;
    }

    public static OverlayOptions Copy(OverlayOptions o) => new()
    {
        Alpha=o.Alpha, Scale=o.Scale, Position=o.Position, Tint=o.Tint, Columns=o.Columns,
        AchievementProgress=o.AchievementProgress, Weekly=o.Weekly, TodaySessions=o.TodaySessions, Clock=o.Clock, Duration=o.Duration, Order=[..o.Order ?? []], Hidden=[..o.Hidden]
    };
    public static OverlayOptions Recommend(Game game,OverlayOptions basis,List<string> available)
    {
        string[] preferred=Genre(game) switch
        {
            "拉力赛" or "开放世界竞速" when available.Contains("车速") => ["车速","赛段距离","制动","油门","转向","时长"],
            "模拟经营" or "策略" or "生存" => ["时长","时间","今日","近七日","休息"],
            "动作冒险" or "角色扮演" => ["时长","成就","累计","近七日"],
            "动作闯关" or "合作" => ["时长","今日场次","成就","休息"],
            _ => ["时长","时间","今日"]
        };
        var result=Copy(basis);
        result.Order=preferred.Where(available.Contains).ToList();
        if (result.Order.Count==0) result.Order.Add("今日");
        foreach(var name in Widgets.Names)
            if (Widgets.Visible(result,name)!=result.Order.Contains(name)) Widgets.Toggle(result,name);
        return result;
    }

    public static OverlayOptions Layout(Preferences prefs,Game? g) =>
        g==null ? prefs.Hud : prefs.Profiles.GetValueOrDefault(g.Id)?.Layout ?? prefs.Hud;
}
