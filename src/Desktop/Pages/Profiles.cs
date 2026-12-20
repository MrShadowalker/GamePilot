namespace GamePilot;
partial class Shell
{
    void Change(Action update) { update(); Save(); SyncLive(); Render(); }
    void Line(string name, string detail, FrameworkElement actions)
    {
        var block = new StackPanel();
        block.Children.Add(Text(name, 16, fg, true)); block.Children.Add(Gap(6));
        var note = Text(detail, 13, sub); note.ToolTip = detail; block.Children.Add(note);
        body.Children.Add(Box(Pair(block, actions), card, 13, 17)); body.Children.Add(Gap(10));
    }
    StackPanel Choice(string[] names, int index, Action<int> set)
    {
        var row = Row();
        foreach (var i in Enumerable.Range(0, names.Length)) Append(row, Button(Text(names[i], 13, index == i ? lime : fg, index == i), () => Change(() => set(i)), index == i ? "#31412A" : hover, 12, 34), 6);
        return row;
    }
    void GamePage()
    {
        var g = games.FirstOrDefault(x => x.Id == selected);
        if (g == null) { body.Children.Add(ActionBtn("返回游戏库", ReturnToCatalog)); return; }
        var profile = prefs.For(g.Id);
        var hero = Cover(g, true); hero.Height = 206;
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(Text((g.Local ? "本地游戏" : "STEAM    /    " + g.Id) + "      ·      " + Played(g) + (g.Bytes > 0 ? $"      ·      {g.Bytes / 1073741824d:N1} GiB" : ""), 13, lime, true));
        info.Children.Add(Gap(10)); info.Children.Add(Text(g.Name, 30, fg, true)); info.Children.Add(Gap(22));
        var row = Row();
        if (!g.Running) row.Children.Add(ActionBtn("启动游戏", () => Launch(g), true, "\uE768"));
        if (g.Id == "690790" && CanReport()) Append(row, ActionBtn("训练报告", Report));
        Append(row, ActionBtn("游戏目录", () => OpenFolder(g))); Append(row, Star(g));
        Append(row, ActionBtn("返回游戏库", ReturnToCatalog));
        info.Children.Add(row);
        hero.Child = new Border { Child = info, Padding = new(26), CornerRadius = new(16), Background = Fade("#FA101418", "#38101418") }; body.Children.Add(hero);
        var plays = history.Rows.Where(x => x.Id == g.Id).ToList(); body.Children.Add(Gap(14)); Line("累计游玩    " + TotalLabel(g, plays.Sum(x => x.Seconds)), "本地记录    /    " + plays.Select(x => x.Session).Distinct().Count() + " 次    ·    今日 " + PlayHistory.Duration(plays.Where(x => x.Day == Today).Sum(x => x.Seconds)), ActionBtn("数据中心", () => Go("数据中心")));
        if (!g.Local) Line("成就与攻略", "查看当前账号的本机进度、解锁条件和攻略。", ActionBtn("查看成就", () => OpenAchievements(g.Id)));
        Section("游戏专属设置", "HUD 管理", () => Go("HUD 管理"));
        Line("GamePilot HUD", Detect.Rally(g) ? "默认隐藏，保留 Rally Pilot 独立导航。" : !prefs.Hud.Enabled || !prefs.Detect ? "全局 HUD 或自动识别已关闭。" : "仅在游戏窗口位于前台时显示。", Choice(["默认", "显示", "隐藏"], profile.Hud == null ? 0 : profile.Hud == true ? 1 : 2, i => profile.Hud = i == 0 ? null : i == 1));
        var plan = CapabilityPlan.Resolve(g.Id, plugins.Where(On), profile, DrivingFeed);
        foreach (var p in plugins.Where(p => p.Info.Scope == "session" && (p.Info.GameIds == null || p.Info.GameIds.Contains(g.Id))))
        {
            var id = p.Info.Id; var off = profile.Off.Contains(id);
            Line(p.Info.Name, !On(p) ? "已全局停用" : !prefs.Detect ? "自动识别已关闭" : off ? "本游戏已停用" : StateText(p.Info, plan, sessions.State(g.Id, id)), !On(p) ? ActionBtn("插件中心", () => Go("插件中心")) : Choice(["自动", "停用"], off ? 1 : 0, i => { if (i == 1) profile.Off.Add(id); else profile.Off.Remove(id); }));
        }
        if (GamePilot.Core.Adapters.DrivingSource.For(g) is { } source) TelemetryLine(g, source);
        if (GamePilot.Core.Adapters.DrivingSource.Supports(g)) Line("驾驶中心", "选择玩家，分析已完成的驾驶记录或导入其他游戏的标准数据。", ActionBtn("驾驶分析", () => { driveGame = GamePilot.Core.Adapters.DrivingSource.For(g)?.Id ?? (Detect.Rally(g) ? "690790" : g.Id); driverFilter = null; runKey = null; Go("驾驶中心"); }));
        if (g.Id == "690790" && results.TryGetValue("Rally", out var data))
        {
            Section("Rally Pilot   /   只读训练报告", "插件中心", () => Go("插件中心"));
            var metrics = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
            foreach (var m in data.Metrics.Take(3))
            {
                var item = new StackPanel(); item.Children.Add(Text(m.Label, 13, sub)); item.Children.Add(Gap(5)); item.Children.Add(Text(m.Value, 16, fg, true)); metrics.Children.Add(item);
            }
            var panel = new StackPanel(); panel.Children.Add(Text(data.Summary, 17, lime, true)); panel.Children.Add(Gap(16)); panel.Children.Add(metrics); body.Children.Add(Box(panel, card, 14, 20)); body.Children.Add(Gap(12));
        }
        Line(g.Local ? "程序位置" : "安装位置", g.Folder, g.Local ? ActionBtn("从列表移除", () => { prefs.Manual.RemoveAll(x => x.Id == g.Id); prefs.Stars.Remove(g.Id); prefs.Profiles.Remove(g.Id); Save(); Go("游戏库"); _ = Refresh(); }) : ActionBtn("打开目录", () => OpenFolder(g)));
    }
    int hudTab;
    void HudPage()
    {
        var o = prefs.Hud;
        var backdrop = new Grid { Height = 206 };
        var g = games.FirstOrDefault(x => x.Running) ?? games.FirstOrDefault(x => x.Id == selected) ?? games.FirstOrDefault();
        if (g != null) backdrop.Children.Add(Cover(g, true));
        backdrop.Children.Add(new Border { Background = Fade("#70101418", "#20101418", 90), CornerRadius = new(16) });
        var badge = Box(Text("效果预览", 12, fg, true), "#A0101418", 8, 8); badge.VerticalAlignment = VerticalAlignment.Top; badge.HorizontalAlignment = HorizontalAlignment.Left; badge.Margin = new(14); backdrop.Children.Add(badge);
        var example = HudText(g, true); var demo = Strip(o, example.Length == 0 ? "请添加可用组件" : example);
        demo.VerticalAlignment = o.Position switch { 0 => VerticalAlignment.Top, 2 => VerticalAlignment.Bottom, _ => VerticalAlignment.Center };
        demo.Margin = new(0, o.Position == 1 ? 24 : 13, 0, 18); backdrop.Children.Add(demo);
        body.Children.Add(backdrop); body.Children.Add(Gap(16));
        Line("全局 HUD", prefs.Detect ? "适用于窗口及无边框模式。游戏详情可单独关闭。" : "请先在设置中开启自动识别。", Choice(["开启", "关闭"], o.Enabled ? 0 : 1, i => o.Enabled = i == 0));
        body.Children.Add(Choice(["组件编排", "显示样式"], hudTab, i => hudTab = i)); body.Children.Add(Gap(12));
        if (hudTab == 0) { WidgetControls(o); return; }
        Line("位置", "跟随游戏窗口，切到其他应用时隐藏。", Choice(["顶部居中", "中下方", "底部居中"], o.Position, i => o.Position = i));
        Line("背景不透明度", "仅调整底色，文字保持清晰。", Choice(["0%", "30%", "55%", "80%", "100%"], Array.IndexOf(new[] { 0, 30, 55, 80, 100 }, o.Alpha), i => o.Alpha = new[] { 0, 30, 55, 80, 100 }[i]));
        Line("大小", "图标与文字同步缩放。", Choice(["75%", "90%", "100%", "125%"], Array.IndexOf(new[] { 75, 90, 100, 125 }, o.Scale), i => o.Scale = new[] { 75, 90, 100, 125 }[i]));
        Line("强调色", "用于 HUD 的状态图标。", Choice(["青柠", "冰蓝", "暖橙", "白色"], o.Tint, i => o.Tint = i));
        Line("恢复默认", "只重置全局 HUD 样式和开关。", ActionBtn("重置", () => Change(() => prefs.Hud = new())));
    }
}
