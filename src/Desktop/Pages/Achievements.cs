using GamePilot.Core.Adapters;
namespace GamePilot;
partial class Shell
{
    string? achievementGame;
    int achievementFilter, achievementPage;
    bool revealHidden;
    List<Achievement> achievements = [];
    string? loadedApp;
    readonly HashSet<string> expanded = [];

    void OpenAchievements(string? id)
    {
        achievementGame = id;
        loadedApp = null;
        achievementPage = achievementFilter = 0;
        revealHidden = false;
        expanded.Clear();
        Go("成就攻略");
    }
    void Community(string id, string? term)
    {
        if (!uint.TryParse(id, out _)) return;
        var url = term == null ? $"https://steamcommunity.com/stats/{id}/achievements/"
            : $"https://steamcommunity.com/app/{id}/guides/?searchText={Uri.EscapeDataString(term)}";
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { Error("无法打开 Steam 社区", e); }
    }
    void Achievements()
    {
        var list = games.Where(g => !g.Local).OrderByDescending(g => steamTotals.GetValueOrDefault(g.Id)).ToList();
        if (list.Count == 0) { body.Children.Add(Text("暂未找到已安装的 Steam 游戏。")); return; }
        var game = list.Find(g => g.Id == achievementGame) ?? list[0];
        if (game.Id != loadedApp)
        {
            achievements = SteamAchievements.Read(game.Id);
            loadedApp = game.Id;
        }
        var menu = new ContextMenu();
        foreach (var g in list)
        {
            var item = new MenuItem { Header = g.Name, IsChecked = g.Id == game.Id };
            item.Click += (_, _) => OpenAchievements(g.Id);
            menu.Items.Add(item);
        }
        var picker = ActionBtn(game.Name + "   ▾", () => menu.IsOpen = true);
        picker.MaxWidth = 350;
        menu.PlacementTarget = picker;
        var tools = Row();
        Append(tools, ActionBtn("刷新", () => { loadedApp = null; Render(); }));
        Append(tools, ActionBtn("Steam 成就", () => Community(game.Id, null)));
        Append(tools, ActionBtn("社区攻略", () => Community(game.Id, "")));
        body.Children.Add(Pair(picker, tools));
        body.Children.Add(Gap(14));
        if (achievements.Count == 0)
        {
            body.Children.Add(Text("本机没有可读的成就定义。可打开 Steam 成就页核对。", 14, sub));
            return;
        }
        var count = achievements.Count(a => a.Earned == true);
        string summary = achievements.Any(a => a.Earned == null) ? $"共 {achievements.Count} 项 · 个人进度未知" :
            $"已解锁 {count} / {achievements.Count}    ·    {count * 100d / achievements.Count:F0}%";
        Line(summary, "当前 Steam 账号的本地缓存，可能晚于平台。", ActionBtn(revealHidden ? "隐藏剧透" : "显示隐藏条件", () => { revealHidden = !revealHidden; Render(); }));
        var rows = achievements.Where(a => achievementFilter switch { 1 => a.Earned == false, 2 => a.Earned == true, _ => true }).ToList();
        const int size = 12;
        achievementPage = Math.Clamp(achievementPage, 0, Math.Max(0, (rows.Count - 1) / size));
        var pager = Row();
        if (achievementPage > 0) Append(pager, ActionBtn("上一页", () => { achievementPage--; Render(); }));
        Append(pager, Text($"{achievementPage + 1} / {Math.Max(1, (rows.Count + size - 1) / size)}", 14, sub));
        if ((achievementPage + 1) * size < rows.Count) Append(pager, ActionBtn("下一页", () => { achievementPage++; Render(); }));
        body.Children.Add(Pair(Choice(["全部", "未解锁", "已解锁"], achievementFilter, i => { achievementFilter = i; achievementPage = 0; }), pager));
        body.Children.Add(Gap(12));
        if (rows.Count == 0) body.Children.Add(Text("此筛选下没有可显示的成就。", 14, sub));
        foreach (var a in rows.Skip(achievementPage * size).Take(size))
        {
            bool hide = !revealHidden && a.Hidden && a.Earned != true;
            var actions = Row();
            if (!hide)
            {
                if (Tips.ContainsKey((game.Id, a.Id)))
                    Append(actions, ActionBtn(expanded.Contains(a.Id) ? "收起" : "攻略", () => { if (!expanded.Add(a.Id)) expanded.Remove(a.Id); Render(); }, true));
                Append(actions, ActionBtn("搜攻略", () => Community(game.Id, a.Title)));
            }
            var title = (a.Earned switch { true => "✓  ", false => "○  ", _ => "?  " }) + (hide ? "隐藏成就" : a.Title);
            var text = hide ? "解锁后显示，或主动显示隐藏条件。" : a.Description;
            Line(title, text.Length == 0 ? "未提供说明" : text, actions);
            if (!hide && expanded.Contains(a.Id) && Tips.TryGetValue((game.Id, a.Id), out var note))
            {
                var help = Text(note, 14, lime); help.TextWrapping = TextWrapping.Wrap;
                body.Children.Add(Box(help, card, 10, 14)); body.Children.Add(Gap(10));
            }
        }
    }
    static readonly Dictionary<(string Game, string Id), string> Tips = new()
    {
        [("2215430", "livinglegend")] = "先完成本篇主线，再按地区清理支线和探索项目。核对本篇未解锁项时，把壹岐岛和奇谭模式的成就分开，避免为本篇全成就多跑一轮。",
        [("2215430", "_autoGenTrophy_0001")] = "跟随序章指引寻找家传太刀，按任务标记潜行并取回武器。此项随剧情推进，无需额外收集。",
        [("690790", "1")] = "单独建立启用专家伤害的拉力赛，优先选熟悉的短赛段，以完赛为目标。统计的是赛段，别把维修区算进去。保留原有练习赛事的设置。",
        [("690790", "2")] = "从自由模式创建一场短的自定义冠军赛，完成最后一个赛段并进入冠军赛结算。只跑计时赛或保存赛事模板不会完成目标。",
        [("690790", "3")] = "在购买车辆页面检查二手车源，优先选择尚未拥有且价格较低的车型。每次确认车辆已入库再计数，留出维修预算。",
        [("1849250", "1")] = "进入精彩时刻，先选熟悉的车辆和短赛段。开跑前看清金牌条件，先稳定完赛再压缩用时，逐项核对五枚金牌。",
        [("1849250", "2")] = "进入生涯模式，选择创建车队并完成车队设置。先确认存档位置，保留已有生涯进度。",
        [("1849250", "4")] = "按生涯日历推进首个赛季并完成赛季结算。预留维修预算，优先保证能持续参赛。",
        [("1551360", "ACHIEVEMENT_1")] = "完成开场驾驶流程，沿路线抵达墨西哥嘉年华，等待引导结束后查看解锁状态。",
        [("1551360", "ACHIEVEMENT_2")] = "在地图选择一场短距离普通赛事，按检查点跑完全程并进入结算。只在开放世界开到终点不算完成赛事。"
    };
}
