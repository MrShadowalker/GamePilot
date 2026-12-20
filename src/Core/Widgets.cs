namespace GamePilot.Core;
public static class Widgets
{
    public static readonly string[] Names = ["时长", "时间", "今日", "累计", "游戏", "休息", "日期", "车速", "油门", "制动", "转向", "赛段距离", "成就", "今日场次", "近七日", "其他插件"];
    public static List<string> Order(OverlayOptions o) => (o.Order ?? []).Concat(Names).Where(Names.Contains).Distinct().ToList();
    public static bool Visible(OverlayOptions o, string name) => name switch { "时长" => o.Duration, "时间" => o.Clock, "成就" => o.AchievementProgress, "今日场次" => o.TodaySessions, "近七日" => o.Weekly, _ => !o.Hidden.Contains(name) };
    public static void Toggle(OverlayOptions o, string name)
    {
        if (name == "时长") o.Duration = !o.Duration;
        else if (name == "时间") o.Clock = !o.Clock;
        else if (name == "成就") o.AchievementProgress = !o.AchievementProgress;
        else if (name == "近七日") o.Weekly = !o.Weekly;
        else if (name == "今日场次") o.TodaySessions = !o.TodaySessions;
        else if (!o.Hidden.Remove(name)) o.Hidden.Add(name);
    }
    public static void Shift(OverlayOptions o, string name, int delta, List<string>? allowed = null)
    {
        var list = Order(o); var active = allowed ?? list; int a = active.IndexOf(name), b = a + delta;
        if (a < 0 || b < 0 || b >= active.Count) return;
        (a,b)=(list.IndexOf(active[a]),list.IndexOf(active[b]));
        if (a < 0 || b < 0) return;
        (list[a], list[b]) = (list[b], list[a]); o.Order = list;
    }
    public static string Compose(OverlayOptions o, Dictionary<string, string> values)
    {
        var list = Order(o).Where(n => Visible(o, n) && values.ContainsKey(n)).Select(n => n == "其他插件" ? values[n] : n + "  " + values[n]);
        return string.Join("\n", list.Chunk(Math.Clamp(o.Columns, 1, 4)).Select(row => string.Join("   ·   ", row)));
    }
}
