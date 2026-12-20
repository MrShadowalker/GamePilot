namespace GamePilot.Core;
public static class Widgets
{
    public static readonly string[] Names = ["时长", "时间", "今日", "累计", "游戏", "休息", "日期", "车速", "油门", "制动", "转向", "赛段距离", "其他插件"];
    public static List<string> Order(OverlayOptions o) => (o.Order ?? []).Concat(Names).Where(Names.Contains).Distinct().ToList();
    public static bool Visible(OverlayOptions o, string name) => name switch { "时长" => o.Duration, "时间" => o.Clock, _ => !o.Hidden.Contains(name) };
    public static void Toggle(OverlayOptions o, string name)
    {
        if (name == "时长") o.Duration = !o.Duration;
        else if (name == "时间") o.Clock = !o.Clock;
        else if (!o.Hidden.Remove(name)) o.Hidden.Add(name);
    }
    public static void Shift(OverlayOptions o, string name, int delta)
    {
        var list = Order(o); int a = list.IndexOf(name), b = a + delta;
        if (a < 0 || b < 0 || b >= list.Count) return;
        (list[a], list[b]) = (list[b], list[a]); o.Order = list;
    }
    public static string Compose(OverlayOptions o, Dictionary<string, string> values)
    {
        var list = Order(o).Where(n => Visible(o, n) && values.ContainsKey(n)).Select(n => n == "其他插件" ? values[n] : n + "  " + values[n]);
        return string.Join("\n", list.Chunk(Math.Clamp(o.Columns, 1, 4)).Select(row => string.Join("   ·   ", row)));
    }
}
