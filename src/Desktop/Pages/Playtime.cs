using GamePilot.Core.Adapters;
namespace GamePilot;
partial class Shell
{
    Dictionary<string, long> steamTotals = [];
    bool FromSteam(Game game) => !game.Local && steamTotals.ContainsKey(game.Id);
    string TotalLabel(Game game, long localSeconds)
    {
        if (FromSteam(game)) return "Steam · " + PlayHistory.Duration(steamTotals[game.Id]);
        return localSeconds > 0 ? "本机 · " + PlayHistory.Duration(localSeconds) : "暂无记录";
    }
    async Task UpdateSteam()
    {
        var totals = await Task.Run(SteamHours.ReadActive);
        bool changed = totals.Count != steamTotals.Count || totals.Any(x => !steamTotals.TryGetValue(x.Key, out var old) || old != x.Value);
        steamTotals = totals;
        if (changed && !closing && !busy && page is "游戏库" or "游戏详情" or "数据中心") Render();
    }

    void SteamRanking(List<Game> installed)
    {
        var sorted = installed.OrderByDescending(g => steamTotals[g.Id]).ToList();
        long total = sorted.Sum(g => steamTotals[g.Id]);
        Line("已安装游戏累计    " + PlayHistory.Duration(total), $"当前 Steam 账号    ·    已读取 {installed.Count} / {games.Count(g => !g.Local)} 款    ·    不叠加本机时长", ActionBtn("查看游戏库", () => { ClearCatalog(GameSource.Steam); prefs.Catalog.Sort = GameSort.Hours; prefs.Catalog.Reverse = false; Save(); Go("游戏库"); }));
        body.Children.Add(Gap(8));
        int index = 0;
        foreach (var g in sorted)
        {
            var cover = Cover(g, false); cover.Width = 86; cover.Height = 41; cover.Margin = new(0, 0, 15, 0);
            var track = new Grid { Height = 4, Margin = new(0, 8, 24, 0) };
            var ratio = steamTotals[g.Id] / (double)Math.Max(1, steamTotals[sorted[0].Id]);
            track.ColumnDefinitions.Add(new() { Width = new GridLength(ratio, GridUnitType.Star) }); track.ColumnDefinitions.Add(new() { Width = new GridLength(1 - ratio, GridUnitType.Star) });
            track.Children.Add(new Border { Background = Brush(index < 3 ? lime : "#83A8A8"), CornerRadius = new(2) });
            var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; caption.Children.Add(Text(g.Name, 14, fg, true)); caption.Children.Add(track);
            var row = new DockPanel(); var rank = Text((++index).ToString("00"), 13, sub, true); rank.Width = 36; row.Children.Add(rank); row.Children.Add(cover);
            var time = Text(PlayHistory.Duration(steamTotals[g.Id]), 15, fg, true); time.Width = 162; time.TextAlignment = TextAlignment.Right;
            row.Children.Add(Pair(caption, time)); var tile = Button(row, () => Details(g), card, 16, 60); tile.HorizontalContentAlignment = HorizontalAlignment.Stretch; body.Children.Add(tile); body.Children.Add(Gap(7));
        }
    }
}
