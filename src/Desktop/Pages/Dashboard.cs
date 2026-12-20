using System.Windows.Controls.Primitives;
namespace GamePilot;
partial class Shell
{
    PlayHistory history = new();
    int period;
    bool? showSteam;
    static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    void InitData()
    {
        if (preview) return;
        foreach (var p in catalog.Where(p => prefs.Installed.Contains(p.Info.Id) && plugins.All(q => q.Info.Id != p.Info.Id))) plugins.Add(p);
        try { history = PlayHistory.Open(Path.Combine(local, "playtime.json")); } catch { warning = "时长记录无法读取。为保护原文件，本次仅在内存中统计。"; }
    }
    void Track(IEnumerable<Game> list)
    {
        try { history.Update(list, DateTimeOffset.Now); } catch { warning = "时长记录保存失败，请检查本地目录。"; }
    }
    void Dashboard()
    {
        var steamGames = games.Where(FromSteam).ToList();
        if (steamGames.Count > 0)
        {
            bool steam = showSteam ?? history.Rows.Count == 0;
            body.Children.Add(Pair(Text("数据来源", 14, sub), Choice(["Steam 累计", "本机统计"], steam ? 0 : 1, i => showSteam = i == 0))); body.Children.Add(Gap(14));
            if (steam) { SteamRanking(steamGames); return; }
        }
        var days = new[] { 7, 30, 0 }[period];
        var rows = history.Rows.Where(x => days == 0 || x.Day > Today.AddDays(-days)).ToList();
        var total = rows.Sum(x => x.Seconds);
        var rank = rows.GroupBy(x => x.Id).Select(x => new { Game = x.Last(), Seconds = x.Sum(r => r.Seconds), Count = x.Select(r => r.Session).Distinct().Count() }).OrderByDescending(x => x.Seconds).ToList();
        body.Children.Add(Pair(Text(prefs.Detect ? "本机记录    /    含后台运行时间，多款游戏分别计时" : "自动识别已关闭，已暂停计时", 13, sub), Choice(["近 7 天", "近 30 天", "全部"], period, i => period = i))); body.Children.Add(Gap(16));
        var cards = new UniformGrid { Columns = 4, Margin = new(-5, 0, -5, 0) };
        void Stat(string title, string number, string color)
        {
            var p = new StackPanel(); p.Children.Add(Text(title, 13, sub)); p.Children.Add(Gap(10)); p.Children.Add(Text(number, 20, color, true));
            var b = Box(p, card, 14, 17); b.Margin = new(5, 0, 5, 0); cards.Children.Add(b);
        }
        Stat("游玩时长", PlayHistory.Duration(total), lime); Stat("启动会话", rows.Select(r => r.Session).Distinct().Count() + " 次", fg); Stat("玩过的游戏", rank.Count + " 款", fg); Stat("活跃天数", rows.Select(r => r.Day).Distinct().Count() + " 天", fg);
        body.Children.Add(cards);
        Section(days == 7 ? "最近 7 天" : "最近 30 天", "游戏库", () => Go("游戏库"));
        var chart = new UniformGrid { Rows = 1, Height = 184 };
        var axis = Enumerable.Range(0, days == 7 ? 7 : 30).Reverse().Select(i => Today.AddDays(-i)).ToList();
        var daily = rows.GroupBy(r => r.Day).ToDictionary(x => x.Key, x => x.Sum(r => r.Seconds));
        var max = Math.Max(1, daily.Values.DefaultIfEmpty().Max());
        foreach (var day in axis)
        {
            long seconds = daily.GetValueOrDefault(day);
            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, ToolTip = day.ToString("MM/dd") + "   " + PlayHistory.Duration(seconds) };
            if (days == 7) { var value = Text(seconds == 0 ? "—" : PlayHistory.Duration(seconds), 12, sub); value.HorizontalAlignment = HorizontalAlignment.Center; col.Children.Add(value); col.Children.Add(Gap(6)); }
            col.Children.Add(new Border { CornerRadius = new(5), Height = Math.Max(3, 115d * seconds / max), Background = Brush(seconds == 0 ? dim : day == Today ? lime : "#86ACA2"), Margin = new(3, 0, 3, 0), MaxWidth = 54 }); col.Children.Add(Gap(9));
            var date = Text(days == 7 ? day.ToString("MM/dd") : day.Day.ToString(), 12, day == Today ? lime : sub); date.HorizontalAlignment = HorizontalAlignment.Center; col.Children.Add(date); chart.Children.Add(col);
        }
        body.Children.Add(Box(chart, card, 14, 17));
        Section("游戏时长排行", "统计设置", () => Go("设置"));
        if (rank.Count == 0) Line("还没有游玩记录", "从本版首次识别游戏起统计。此前的 Steam 时长不计入。", ActionBtn("浏览游戏库", () => Go("游戏库")));
        foreach (var item in rank)
        {
            var g = games.Find(g => g.Id == item.Game.Id);
            var row = Row(); row.Children.Add(Text(PlayHistory.Duration(item.Seconds), 15, lime, true)); if (g != null) Append(row, ActionBtn("详情", () => Details(g)));
            Line(item.Game.Name, $"{item.Count} 次会话     ·     占比 {item.Seconds / (double)Math.Max(1, total):P1}     ·     最近 {item.Game.Day:MM/dd}", row);
        }
    }
}
