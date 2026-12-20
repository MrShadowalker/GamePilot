using GamePilot.Core.Activity;
using GamePilot.Core.Domains.Driving;
using System.Windows.Controls.Primitives;
namespace GamePilot;
partial class Shell
{
    string? driverFilter, driveGame, runKey;
    static string Percent(double? v) => v is null ? "未知" : v.Value.ToString("P1");
    static string Speed(double? v) => v == null ? "未知" : $"{v:N1} km/h";
    string DriverName(string? id) => drivers.Drivers.Find(x => x.Id == id)?.Name ?? "待确认";
    GamePilot.Core.Adapters.DrivingSource? SelectedNative => driveGame == null ? null :
        GamePilot.Core.Adapters.DrivingSource.For(new Game(driveGame, "", "", 0, 0));
    void DrivingPage()
    {
        if (pulseText.Parent is Panel parent) parent.Children.Remove(pulseText);
        UpdatePulse();
        var actions = Row();
        Append(actions, ActionBtn("玩家管理", () => EditDriver(driverFilter)));
        if (RallyEnabled && SelectedNative == null) Append(actions, ActionBtn(bridgeBusy ? "同步中" : "同步跑次", async () => await SyncDrives()));
        Append(actions, ActionBtn("导入数据", ImportDrive, true));
        var status = new StackPanel(); status.Children.Add(pulseText); status.Children.Add(Gap(5));
        var detail = Text(SelectedNative is { } native ? $"本机 UDP {native.Port} · 结束后自动归档" : syncNote + (RallyEnabled ? recorder.Label : ""), 12, sub); detail.ToolTip = detail.Text; status.Children.Add(detail);
        body.Children.Add(Box(Pair(status, actions), card, 12, 14)); body.Children.Add(Gap(14));
        var filters = new WrapPanel();
        void Filter(string label, string? id)
        {
            bool chosen = id == driverFilter;
            Append(filters, Button(Text(label, 13, chosen ? lime : fg, chosen), () => { driverFilter = id; runKey = null; Render(); }, chosen ? "#31412A" : hover, 13, 34), 5);
        }
        Filter("全部玩家", null); foreach (var d in drivers.Drivers) Filter(d.Name, d.Id); Filter("待确认", DriverBook.Unknown);
        var gameNames = drivers.Runs.Values.GroupBy(r => r.Game).ToDictionary(x => x.Key, x => x.First().GameName);
        foreach (var g in games) if (g.Id == driveGame) gameNames[g.Id] = g.Name;
        var menu = new ContextMenu();
        void AddGameFilter(string? id, string name) { var item = new MenuItem { Header = name, IsChecked = id == driveGame }; item.Click += (_, _) => { driveGame = id; runKey = null; Render(); }; menu.Items.Add(item); }
        AddGameFilter(null, "全部游戏"); foreach (var pair in gameNames) AddGameFilter(pair.Key, pair.Value);
        var gameButton = ActionBtn(gameNames.GetValueOrDefault(driveGame ?? "", "全部游戏"), () => menu.IsOpen = true, false, "\uE71C"); gameButton.MaxWidth = 230; menu.PlacementTarget = gameButton; menu.Placement = PlacementMode.Bottom; body.Children.Add(Pair(filters, gameButton));
        var driver = drivers.Drivers.Find(x => x.Id == driverFilter);
        if (driver != null) { body.Children.Add(Gap(10)); body.Children.Add(Text("训练目标    " + driver.Goal, 13, lime)); }
        var runs = drivers.History(driverFilter, driveGame).ToList();
        var selectedRun = runs.Find(r => r.Key == runKey) ?? runs.FirstOrDefault();
        if (selectedRun == null)
        {
            body.Children.Add(Gap(18)); body.Children.Add(Box(Text("没有匹配的跑次。可导入驾驶文件，或结束一次采集后查看。", 14, sub), card, 14, 24)); return;
        }
        var run = selectedRun; var s = run.Stats;
        var owner = drivers.Owner(run);
        string source = drivers.Overrides.ContainsKey(run.Key) ? "本机指定" : run.Confirmed != null ? "原始标注" : run.Suggestion != null ? "建议 " + DriverName(run.Suggestion) : "未标注";
        Section(run.Route, "归属 · " + DriverName(owner) + "   /   " + source, () => AssignDriver(run));
        body.Children.Add(Text($"{run.GameName}    ·    {DateTimeOffset.FromUnixTimeMilliseconds(run.Started).LocalDateTime:yyyy-MM-dd HH:mm}    ·    {s.Frames:N0} 帧    ·    覆盖 {Percent(s.Coverage)}    ·    {s.Gaps} 处空档", 13, sub));
        body.Children.Add(Gap(12));
        var tiles = new UniformGrid { Columns = 4, Margin = new(-4, 0, -4, 0) };
        void Stat(string label, string value, string tip)
        {
            var stack = new StackPanel(); stack.Children.Add(Text(label, 12, sub)); stack.Children.Add(Gap(4)); stack.Children.Add(Text(value, 18, fg, true));
            var tile = Box(stack, card, 12, 14); tile.Margin = new(4); tile.ToolTip = tip; tiles.Children.Add(tile);
        }
        Stat("平均速度", Speed(s.AverageKmh), "按有效时间加权，包含停车");
        Stat("最高速度", Speed(s.TopKmh), "有效速度样本中的最大值");
        Stat("制动时间占比", Percent(s.BrakeShare), $"移动期间刹车超过 5% · 有效制动通道 {s.BrakeKnownMs / 1000d:N1} 秒");
        Stat("持续制动", s.BrakeEvents is int n ? $"{n} 次" : "未知", "刹车超过 5% 且至少持续 150 毫秒");
        Stat("油门时间占比", Percent(s.ThrottleShare), "移动时油门超过 5%");
        Stat("滑行时间占比", Percent(s.CoastShare), "移动时两踏板均不超过 5%");
        Stat("油刹重叠", Percent(s.OverlapShare), "两踏板均超过 5%，左脚刹车也可能产生重叠");
        Stat("转向变化率", s.SteeringRate is double rate ? $"{rate:N2} /秒" : "未知", "每秒归一化转向量的绝对变化，不代表方向盘角度");
        body.Children.Add(tiles);
        var prior = drivers.Baseline(run).ToList();
        var baseline = !run.Complete ? "未确认完赛，仅展示本场数据。" : prior.Count == 0 ? "暂无同条件基准，保留本场数据。" : $"此前同条件 {prior.Count} 场  ·  平均制动占比 {Percent(prior.Average(x => x.Stats.BrakeShare))}";
        var insight = s.BrakeKnownMs < 10000 || s.BrakeKnownMs < s.MovingMs * .9 ? "刹车通道有效时长不足，暂不评价。" :
            s.BrakeEvents == 0 ? "未发现持续制动。可在低速练习区练习提前、平稳地制动。" :
            $"记录到 {s.BrakeEvents} 次持续制动。可结合入弯位置复查制动时机。";
        body.Children.Add(Gap(7)); Line(insight, baseline, ActionBtn("更正玩家", () => AssignDriver(run)));
        Section($"驾驶记录   /   {runs.Count} 场", "清除筛选", () => { driverFilter = driveGame = runKey = null; Render(); });
        foreach (var item in runs)
        {
            var label = Text(item.Route, 14, item.Key == run.Key ? lime : fg, true);
            var meta = Text($"{item.GameName}   ·   {DriverName(drivers.Owner(item))}   ·   {DateTimeOffset.FromUnixTimeMilliseconds(item.Started).LocalDateTime:MM/dd HH:mm}", 12, sub);
            var b = Button(Pair(label, meta), () => { runKey = item.Key; screen.ScrollToTop(); Render(); }, item.Key == run.Key ? "#293229" : card, 14, 43);
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch; body.Children.Add(b); body.Children.Add(Gap(5));
        }
    }
}
