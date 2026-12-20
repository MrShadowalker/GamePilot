using GamePilot.Core.Adapters;
namespace GamePilot;
partial class Shell
{
    string? achievementGame;
    int achievementFilter, achievementPage;
    // Per-game view state only. Never change Steam's unlock flags.
    readonly Dictionary<string, bool> visibility = [];
    bool Visible(Achievement a) => !a.Hidden || visibility.GetValueOrDefault(a.Id, a.Earned == true);
    void SetVisible(Achievement a, bool show)
    {
        visibility[a.Id] = show;
        if (!show) expanded.Remove(a.Id);
    }
    List<Achievement> achievements = [];
    string? loadedApp;
    GamePilot.Core.GuideBook? book;
    readonly HashSet<string> expanded = [];

    void OpenAchievements(string? id)
    {
        achievementGame = id;
        loadedApp = null;
        achievementPage = achievementFilter = 0;
        visibility.Clear();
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
            visibility.Clear();
            expanded.Clear();
            achievements = SteamAchievements.Read(game.Id);
            book = GamePilot.Core.GuideBook.Load(game.Id);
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
        var secrets = achievements.Where(a => a.Hidden).ToList();
        var bulk = Row();
        if (secrets.Count > 0)
        {
            var showAll = secrets.Any(a => !Visible(a));
            Append(bulk, ActionBtn(showAll ? "揭晓全部隐藏成就" : "收起全部隐藏成就", () =>
            {
                foreach (var secret in secrets) SetVisible(secret, showAll);
                Render();
            }));
        }
        var covered = achievements.Count(a => book?.Tips.ContainsKey(a.Id) == true);
        Line(summary, $"本地中文攻略 {covered} / {achievements.Count}    ·    进度来自 Steam 缓存，可能有延迟", bulk);
        var rows = achievements.Where(a => achievementFilter switch { 1 => a.Earned == false, 2 => a.Earned == true, 3 => a.Hidden, _ => true }).ToList();
        if (achievementFilter == 3) rows = rows.OrderBy(a => a.Earned == true).ToList();
        const int size = 12;
        achievementPage = Math.Clamp(achievementPage, 0, Math.Max(0, (rows.Count - 1) / size));
        var pager = Row();
        if (achievementPage > 0) Append(pager, ActionBtn("上一页", () => { achievementPage--; Render(); }));
        Append(pager, Text($"{achievementPage + 1} / {Math.Max(1, (rows.Count + size - 1) / size)}", 14, sub));
        if ((achievementPage + 1) * size < rows.Count) Append(pager, ActionBtn("下一页", () => { achievementPage++; Render(); }));
        body.Children.Add(Pair(Choice(["全部", "未解锁", "已解锁", $"隐藏成就 {secrets.Count}"], achievementFilter, i => { achievementFilter = i; achievementPage = 0; }), pager));
        body.Children.Add(Gap(12));
        if (rows.Count == 0) body.Children.Add(Text("此筛选下没有可显示的成就。", 14, sub));
        foreach (var a in rows.Skip(achievementPage * size).Take(size))
        {
            bool hide = !Visible(a);
            var actions = Row();
            if (a.Hidden)
                Append(actions, ActionBtn(hide ? "查看此项" : "再次隐藏", () => { SetVisible(a, hide); Render(); }, hide));
            if (!hide)
            {
                if (book?.Tips.ContainsKey(a.Id) == true)
                    Append(actions, ActionBtn(expanded.Contains(a.Id) ? "收起攻略" : "本地攻略", () => { bool opening=expanded.Add(a.Id);
                        if(!opening) expanded.Remove(a.Id);
                        Render();
                        if(opening && page=="成就攻略" && Visible(a) && IsVisible && WindowState!=WindowState.Minimized &&
                            book?.Tips.TryGetValue(a.Id,out var tip)==true && !string.IsNullOrWhiteSpace(tip))
                            Stats?.Success(Feature.GuideRead); }, true));
                Append(actions, ActionBtn("Steam 搜攻略", () => Community(game.Id, a.Title)));
            }
            var title = (a.Earned switch { true => "✓  ", false => "○  ", _ => "?  " }) + (hide ? "隐藏成就" : a.Title);
            var text = hide ? "查看后会显示名称和解锁条件，可能涉及剧透。" : a.Description;
            var info = new StackPanel();
            var heading = new DockPanel();
            if (a.Hidden)
            {
                var badge = Box(Text("隐藏", 12, "#FFD28A", true), "#48371F", 5, 5);
                badge.Margin = new Thickness(0, 0, 9, 0);
                heading.Children.Add(badge);
            }
            var caption = Text(title, 16, fg, true);
            caption.TextWrapping = TextWrapping.Wrap;
            heading.Children.Add(caption);
            info.Children.Add(heading);
            info.Children.Add(Gap(5));
            var condition = Text(text.Length == 0 ? "未提供说明" : text, 13, sub);
            condition.TextWrapping = TextWrapping.Wrap;
            info.Children.Add(condition);
            body.Children.Add(Box(Pair(info, actions), card, 13, 17));
            body.Children.Add(Gap(10));
            if (!hide && expanded.Contains(a.Id) && book != null && book.Tips.TryGetValue(a.Id, out var note))
            {
                var help = Text(note, 14, lime); help.TextWrapping = TextWrapping.Wrap;
                var panel = new StackPanel();
                panel.Children.Add(Text("解锁提示   ·   社区草稿，未逐项实测", 12, sub));
                panel.Children.Add(Gap(6));
                panel.Children.Add(help);
                panel.Children.Add(Gap(6));
                var advice = Text(book.Advice, 13, sub);
                advice.TextWrapping = TextWrapping.Wrap;
                panel.Children.Add(advice);
                var links = Row();
                foreach (var source in book.Sources.Skip(1))
                {
                    if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.Scheme != "https"
                        || uri.UserInfo.Length != 0 || uri.HostNameType != UriHostNameType.Dns) continue;
                    var reference = ActionBtn("游戏参考 ↗ " + uri.Host, () =>
                    {
                        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
                        catch (Exception e) { Error("无法打开参考资料", e); }
                    });
                    reference.ToolTip = uri.AbsoluteUri;
                    Append(links, reference);
                }
                panel.Children.Add(links);
                body.Children.Add(Box(panel, card, 10, 14)); body.Children.Add(Gap(10));
            }
        }
    }
}
