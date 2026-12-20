using GamePilot.Core.Adapters;
namespace GamePilot;
partial class Shell
{
    static string Describe(Manifest m)
    {
        var groups = (m.Domains ?? []).Select(d => d switch
        {
            "activity" => "游玩",
            "wellbeing" => "休息",
            "rally" => "拉力赛",
            "driving" => "驾驶",
            "library" => "游戏库",
            _ => d
        });
        return string.Join("   ·   ", new[] { m.Scope == "session" ? "会话" : "按需读取", "API " + m.Api }.Concat(groups));
    }
    static string StateText(Manifest m, CapabilityPlan plan, string state)
    {
        if (plan.Blocked.TryGetValue(m.Id, out var reason)) return reason;
        var absent = (m.Optional ?? []).Except(plan.Available).ToList();
        if (absent.Count != 0) return state + "   /   可选输入缺失 " + string.Join(", ", absent);
        return state + "   /   " + (m.Api == 1 ? "兼容模式" : "依赖已满足");
    }

}
