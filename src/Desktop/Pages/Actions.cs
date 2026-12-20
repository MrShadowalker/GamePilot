using System.Windows.Controls.Primitives;
namespace GamePilot;
partial class Shell
{
    void Catalog()
    {
        var bar = Row(); var list = new UniformGrid { Columns = 4, Margin = new Thickness(-6, 20, -6, 0) };
        var search = new TextBox { Text = filter, Width = 210, FontSize = 14, Foreground = Brush(fg), Background = Brush(hover), BorderThickness = new(0), CaretBrush = Brush(lime), VerticalContentAlignment = VerticalAlignment.Center, Height = 35, ToolTip = "按游戏名搜索" };
        var count = Text("", 13, sub);
        void Fill()
        {
            list.Children.Clear();
            var subset = games.Where(g => g.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) && (view == "全部" || view == "收藏" && prefs.Stars.Contains(g.Id) || view == "本地添加" && g.Local));
            foreach (var g in subset) list.Children.Add(Tile(g, true));
            count.Text = list.Children.Count == 0 ? "没有匹配的游戏" : list.Children.Count + " 款";
        }
        var field = Row(); field.Children.Add(Glyph("\uE721", sub, 15));
        var fieldGrid = new Grid(); fieldGrid.Children.Add(search);
        var placeholder = Text("搜索游戏", 13, sub, false, 4); placeholder.IsHitTestVisible = false;
        placeholder.Visibility = filter == "" ? Visibility.Visible : Visibility.Hidden; fieldGrid.Children.Add(placeholder);
        search.TextChanged += (_, _) => placeholder.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Hidden;
        Append(field, fieldGrid); bar.Children.Add(Box(field, hover, 8, 3));
        search.TextChanged += (_, _) => { filter = search.Text; Fill(); };
        foreach (var s in new[] { "全部", "收藏", "本地添加" }) Append(bar, Button(Text(s, 13, view == s ? lime : sub), () => { view = s; Render(); }, view == s ? "#293229" : side));
        body.Children.Add(Pair(bar, count)); body.Children.Add(list); Fill();
    }
    void Launch(Game g)
    {
        try
        {
            if (g.Local)
            {
                if (!File.Exists(g.Folder) || !g.Folder.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new FileNotFoundException("找不到可执行文件。");
                Process.Start(new ProcessStartInfo(g.Folder) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(g.Folder) });
                var i = prefs.Manual.FindIndex(m => m.Id == g.Id);
                if (i >= 0) prefs.Manual[i] = g with { LastPlayed = DateTimeOffset.UtcNow.ToUnixTimeSeconds() }; Save();
            }
            else if (uint.TryParse(g.Id, out _)) Process.Start(new ProcessStartInfo("steam://rungameid/" + g.Id) { UseShellExecute = true });
            notice.Text = "已发送启动请求"; _ = Refresh();
        }
        catch (Exception e) { Error("无法启动游戏", e); }
    }
    void Open(string path)
    {
        try { if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException(path); Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) { Error("找不到文件或目录", e); }
    }
    void OpenFolder(Game g) => Open(g.Local ? Path.GetDirectoryName(g.Folder)! : g.Folder);
    void AddGame()
    {
        var f = new Microsoft.Win32.OpenFileDialog { Title = "添加本地游戏", Filter = "游戏程序 (*.exe)|*.exe", CheckFileExists = true };
        if (f.ShowDialog(this) != true) return;
        if (prefs.Manual.Any(g => string.Equals(g.Folder, f.FileName, StringComparison.OrdinalIgnoreCase))) { notice.Text = "游戏已经在库中"; return; }
        prefs.Manual.Add(new("local-" + Guid.NewGuid().ToString("N"), Path.GetFileNameWithoutExtension(f.FileName), f.FileName, 0, 0, false, true));
        Save(); view = "本地添加"; filter = ""; page = "游戏库"; _ = Refresh();
    }
    void Details(Game g) { selected = g.Id; Go("游戏详情"); }
    bool CanReport() => plugins.Any(p => p.Info.Id == "Rally" && On(p)) && File.Exists(Path.Combine(prefs.ReportFolder, "index.html"));
    void Report() => Open(Path.Combine(prefs.ReportFolder, "index.html"));
    void Extensions()
    {
        body.Children.Add(Text("会话插件随游戏启停，数据插件按需读取。开关只控制 GamePilot 内的插件。", 14, sub)); body.Children.Add(Gap(20));
        foreach (var plugin in plugins)
        {
            var p = plugin.Info; bool active = On(plugin);
            var block = new StackPanel();
            var title = Row(); title.Children.Add(Glyph(p.Id == "Rally" ? "\uE7AD" : "\uEDA2", lime, 21)); title.Children.Add(Text(p.Name, 18, fg, true, 12));
            var tools = Row();
            if (active && p.Id == "Rally" && CanReport()) Append(tools, ActionBtn("查看训练报告", Report));
            var toggle = ActionBtn(active ? "停用" : "启用", () =>
            {
                if (busy) { notice.Text = "正在刷新，请稍后重试"; return; }
                if (active) prefs.Disabled.Add(p.Id);
                else
                {
                    if (!catalog.Contains(plugin) && p.Id is not ("Rally" or "Storage" or "Session") && !prefs.Trusted.Contains(p.Id))
                    {
                        if (MessageBox.Show(this, "插件将以当前用户权限运行。仅启用你信任的程序。\n" + plugin.Binary, "启用第三方插件", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                        prefs.Trusted.Add(p.Id);
                    }
                    prefs.Disabled.Remove(p.Id);
                }
                Save(); SyncLive(); _ = Refresh();
            }, !active);
            Append(tools, toggle); block.Children.Add(Pair(title, tools)); block.Children.Add(Gap(6)); block.Children.Add(Text(p.Description, 13, sub));
            block.Children.Add(Gap(14));
            if (p.Scope == "session") block.Children.Add(Text(!active ? "已停用" : !prefs.Detect ? "自动识别已关闭" : SessionSummary(p.Id), 14, active ? lime : sub));
            else if (active && results.TryGetValue(p.Id, out var data))
            {
                block.Children.Add(Text(data.Summary, 16, lime, true));
                foreach (var m in data.Metrics)
                {
                    block.Children.Add(Gap(12));
                    var metric = Text(m.Value, 14, fg, true); metric.MaxWidth = 405; metric.ToolTip = m.Value;
                    if (m.Fraction is double f)
                    {
                        var line = new Grid();
                        line.ColumnDefinitions.Add(new() { Width = new GridLength(2, GridUnitType.Star) });
                        line.ColumnDefinitions.Add(new() { Width = new GridLength(3, GridUnitType.Star) });
                        line.ColumnDefinitions.Add(new() { Width = new GridLength(114) });
                        var label = Text(m.Label, 14, sub); label.ToolTip = m.Label; line.Children.Add(label);
                        var track = new Grid { Height = 6, Margin = new Thickness(8, 0, 12, 0) };
                        double ratio = Math.Clamp(f, 0, 1);
                        track.ColumnDefinitions.Add(new() { Width = new GridLength(ratio, GridUnitType.Star) });
                        track.ColumnDefinitions.Add(new() { Width = new GridLength(1 - ratio, GridUnitType.Star) });
                        var rail = new Border { CornerRadius = new(3), Background = Brush(dim) }; Grid.SetColumnSpan(rail, 2); track.Children.Add(rail);
                        track.Children.Add(new Border { CornerRadius = new(3), Background = Brush(lime) });
                        track.ToolTip = ratio.ToString("P1"); Grid.SetColumn(track, 1); line.Children.Add(track);
                        metric.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(metric, 2); line.Children.Add(metric); block.Children.Add(line);
                    }
                    else block.Children.Add(Pair(Text(m.Label, 14, sub), metric));
                }
            }
            else block.Children.Add(Text(active ? "读取中…" : "已停用", 14, sub));
            body.Children.Add(Box(block, card, 14, 22)); body.Children.Add(Gap(14));
        }
        if (plugins.Count == 0) body.Children.Add(Text("未发现插件，请检查应用旁的 plugins 目录。", 14, sub));
    }
    void Settings()
    {
        void Setting(string label, string info, Button action)
        {
            var p = new StackPanel(); p.Children.Add(Text(label, 16, fg, true)); p.Children.Add(Gap(7));
            var detail = Text(info, 13, sub); detail.ToolTip = info; p.Children.Add(detail);
            body.Children.Add(Box(Pair(p, action), card, 12, 20)); body.Children.Add(Gap(14));
        }
        Setting("自动识别游戏", "在托盘中也能识别游戏并管理会话插件。关闭后停止会话和 HUD。", ActionBtn(prefs.Detect ? "关闭识别" : "开启识别", () => { prefs.Detect = !prefs.Detect; Save(); SyncLive(); Render(); }));
        Setting("关闭窗口时", prefs.Tray ? "最小化到通知区域，可通过托盘菜单退出。" : "退出 GamePilot，不影响游戏或 Rally Pilot。", ActionBtn(prefs.Tray ? "改为退出" : "改为最小化", () => { prefs.Tray = !prefs.Tray; Save(); Render(); }));
        Setting("Steam 游戏库", Library.Steam == "" ? "未检测到 Steam" : Library.Steam, ActionBtn("重新扫描", () => _ = Refresh()));
        Setting("Rally Pilot 训练报告目录", prefs.ReportFolder, ActionBtn("选择目录", () =>
        {
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择包含 runs.json 的报告目录" };
            if (picker.ShowDialog(this) == true)
            {
                if (!File.Exists(Path.Combine(picker.FolderName, "runs.json"))) { notice.Text = "此目录缺少 runs.json"; return; }
                prefs.ReportFolder = picker.FolderName; Save(); _ = Refresh();
            }
        }));
        Setting("本地偏好设置", local, ActionBtn("打开目录", () => { Directory.CreateDirectory(local); Open(local); }));
        Setting("插件目录", "安装新插件后请重新启动 GamePilot。", ActionBtn("打开目录", () => Open(Path.Combine(home, "plugins"))));
        body.Children.Add(Gap(14)); body.Children.Add(Text("GamePilot   /   0.3.0     ·     Windows x64     ·     本地运行", 13, sub));
        body.Children.Add(Gap(18)); body.Children.Add(ActionBtn("退出 GamePilot", Quit));
    }
}
