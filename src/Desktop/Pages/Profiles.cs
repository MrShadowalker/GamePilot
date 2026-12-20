namespace GamePilot;
partial class Shell
{
    void Change(Action update,Feature? feature=null)
    {
        update();
        if(feature is {} key) SaveUsagePreference(key);
        else Save();
        SyncLive();
        Render();
    }
    void Line(string name, string detail, FrameworkElement actions)
    {
        var block = new StackPanel();
        block.Children.Add(Text(name, 16, fg, true)); block.Children.Add(Gap(6));
        var note = Text(detail, 13, sub); note.ToolTip = detail; block.Children.Add(note);
        body.Children.Add(Box(Pair(block, actions), card, 13, 17)); body.Children.Add(Gap(10));
    }
    StackPanel Choice(string[] names, int index, Action<int> set,Feature? feature=null)
    {
        var row = Row();
        foreach (var i in Enumerable.Range(0, names.Length)) Append(row, Button(Text(names[i], 13, index == i ? lime : fg, index == i), () => Change(() => set(i),i==index ? null : feature), index == i ? "#31412A" : hover, 12, 34), 6);
        return row;
    }
    void GamePage()
    {
        var g = games.FirstOrDefault(x => x.Id == selected);
        if (g == null) { body.Children.Add(ActionBtn("返回游戏库", ReturnToCatalog)); return; }
        var profile = prefs.For(g.Id);
        body.Children.Add(Spotlight(g,true));
        GameStats(g);
        if (!g.Local) Line("成就与攻略", "查看当前账号的本机进度、解锁条件和攻略。", ActionBtn("查看成就", () => OpenAchievements(g.Id)));
        Section("游戏专属设置", "配置本游戏 HUD", () => OpenHud(g));
        Line("GamePilot HUD", Detect.Rally(g) ? "默认隐藏，保留 Rally Pilot 独立导航。" : !prefs.Hud.Enabled || !prefs.Detect ? "全局 HUD 或自动识别已关闭。" : "仅在游戏窗口位于前台时显示。", Choice(["默认", "显示", "隐藏"], profile.Hud == null ? 0 : profile.Hud == true ? 1 : 2, i => profile.Hud = i == 0 ? null : i == 1,Feature.HudSave));
        var plan = CapabilityPlan.Resolve(g.Id, plugins.Where(On), profile, DrivingFeed);
        foreach (var p in plugins.Where(p => p.Info.Scope == "session" && (p.Info.GameIds == null || p.Info.GameIds.Contains(g.Id))))
        {
            var id = p.Info.Id; var off = profile.Off.Contains(id);
            Line(p.Info.Name, !On(p) ? "已全局停用" : !prefs.Detect ? "自动识别已关闭" : off ? "本游戏已停用" : StateText(p.Info, plan, sessions.State(g.Id, id)), !On(p) ? ActionBtn("插件中心", () => Go("插件中心")) : Choice(["自动", "停用"], off ? 1 : 0, i => { if (i == 1) profile.Off.Add(id); else profile.Off.Remove(id); }));
        }
        if (GamePilot.Core.Adapters.DrivingSource.For(g) is { } source) TelemetryLine(g, source);
        if (GamePilot.Core.Adapters.DrivingSource.Supports(g)) Line("驾驶中心", "选择玩家，分析已完成的驾驶记录或导入其他游戏的标准数据。", ActionBtn("驾驶分析", () => { driveGame = GamePilot.Core.Adapters.DrivingSource.For(g)?.Id ?? (Detect.Rally(g) ? "690790" : g.Id); driverFilter = null; runKey = null; Go("驾驶中心"); }));
        if (g.Id == "690790" && RallyEnabled && results.TryGetValue("Rally", out var data))
        {
            Section("Rally Pilot   /   只读训练报告", "查看训练报告", Report);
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
        var backdrop = new Grid { Height = 206 };
        var g = HudSelection();
        HudPicker(g);
        var o = HudPlan.Copy(HudPlan.Layout(prefs,g));
        void Commit(Action action) { action(); SaveLayout(g,o); }
        StackPanel Options(string[] labels,int index,Action<int> set) =>
            HudChoices(labels,index,i=>Commit(()=>set(i)));
        if (g != null) backdrop.Children.Add(Cover(g, true));
        backdrop.Children.Add(new Border { Background = Fade("#70101418", "#20101418", 90), CornerRadius = new(16) });
        var badge = Box(Text("模拟数据", 12, fg, true), "#A0101418", 8, 8); badge.VerticalAlignment = VerticalAlignment.Top; badge.HorizontalAlignment = HorizontalAlignment.Left; badge.Margin = new(14); backdrop.Children.Add(badge);
        var example = HudText(g, true); var demo = Strip(o, example.Length == 0 ? "请添加可用组件" : example);
        demo.VerticalAlignment = o.Position switch { 0 => VerticalAlignment.Top, 2 => VerticalAlignment.Bottom, _ => VerticalAlignment.Center };
        demo.Margin = new(0, o.Position == 1 ? 24 : 43, 0, 18); backdrop.Children.Add(demo);
        body.Children.Add(backdrop); body.Children.Add(Gap(16));
        Line("全局 HUD",prefs.Detect ? "关闭后所有游戏的 GamePilot 浮层都将隐藏。" : "游戏识别已关闭，请先开启游戏识别。",
            Switch(prefs.Hud.Enabled,()=> { prefs.Hud.Enabled=!prefs.Hud.Enabled; SaveUsagePreference(Feature.HudSave); Render(); }));
        if (g!=null)
        {
            var profile=prefs.For(g.Id);
            string hint=Detect.Rally(g) ? "默认隐藏，保留 Rally Pilot 独立导航。开启后叠加低频数据。" : "默认跟随全局开关，仅在游戏位于前台时显示。";
            Line("本游戏显示",hint,HudChoices(["默认","显示","隐藏"],profile.Hud is null ? 0 : profile.Hud.Value ? 1 : 2,
                i=>{var previous=profile.Hud; profile.Hud=i==0 ? null : i==1; SaveUsagePreference(Feature.HudSave,previous!=profile.Hud); Render();}));
        }
        var tabs=HudChoices(["组件编排","显示样式"],hudTab,i=>{hudTab=i; Render();});
        if (g!=null) Append(tabs,ActionBtn("按类型推荐",()=>SaveLayout(g,HudPlan.Recommend(g,o,HudModules(g,o)))));
        body.Children.Add(Pair(tabs,ActionBtn(g==null ? "重置通用布局" : "恢复跟随通用布局",()=>{
            if (g==null) SaveLayout(null,new(){ Enabled=prefs.Hud.Enabled });
            else
            {
                var changed=prefs.For(g.Id).Layout!=null;
                prefs.For(g.Id).Layout=null;
                SaveUsagePreference(Feature.HudSave,changed);
                Render();
            }
        })));
        body.Children.Add(Gap(12));
        if (hudTab == 0) { WidgetControls(o,g,Commit); return; }
        Line("位置", "跟随游戏窗口，切到其他应用时隐藏。", Options(["顶部居中", "中下方", "底部居中"], o.Position, i => o.Position = i));
        Line("背景不透明度", "仅调整底色，文字保持清晰。", Options(["0%", "30%", "55%", "80%", "100%"], Array.IndexOf(new[] { 0, 30, 55, 80, 100 }, o.Alpha), i => o.Alpha = new[] { 0, 30, 55, 80, 100 }[i]));
        Line("大小", "图标与文字同步缩放。", Options(["75%", "90%", "100%", "125%"], Array.IndexOf(new[] { 75, 90, 100, 125 }, o.Scale), i => o.Scale = new[] { 75, 90, 100, 125 }[i]));
        Line("强调色", "用于 HUD 的状态图标。", Options(["青柠", "冰蓝", "暖橙", "白色"], o.Tint, i => o.Tint = i));
    }
}
