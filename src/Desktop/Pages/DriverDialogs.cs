using GamePilot.Core.Activity;
using GamePilot.Core.Adapters;
namespace GamePilot;
partial class Shell
{
    Window DrivingDialog(string title, out StackPanel form)
    {
        form = new StackPanel { Margin = new(24) };
        return new Window
        {
            Owner = this,
            Content = form,
            Title = title,
            Width = 470,
            SizeToContent = SizeToContent.Height,
            Background = Brush(bg),
            FontFamily = FontFamily,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize
        };
    }
    static TextBox Input(Panel form, string title, int limit)
    {
        form.Children.Add(Text(title, 14, sub)); form.Children.Add(Gap(6));
        var box = new TextBox { MaxLength = limit, Background = Brush(hover), Foreground = Brush(fg), CaretBrush = Brush(lime), FontSize = 15, Padding = new(8) };
        form.Children.Add(box); form.Children.Add(Gap(14)); return box;
    }
    static ComboBox Selection(Panel form, string label, IEnumerable<string> values, int selected)
    {
        form.Children.Add(Text(label, 14, sub)); form.Children.Add(Gap(6));
        var box = new ComboBox { ItemsSource = values.ToList(), SelectedIndex = selected, FontSize = 14, Padding = new(8) };
        form.Children.Add(box); form.Children.Add(Gap(14)); return box;
    }
    void EditDriver(string? id)
    {
        var window = DrivingDialog("玩家与跨游戏训练目标", out var form);
        var list = drivers.Drivers.ToList();
        var picker = Selection(form, "档案", new[] { "＋ 新建玩家" }.Concat(list.Select(x => x.Name)), list.FindIndex(x => x.Id == id) + 1);
        var name = Input(form, "昵称", 24); var goal = Input(form, "训练目标", 60);
        Driver? target = null;
        void Load() { target = picker.SelectedIndex > 0 ? list[picker.SelectedIndex - 1] : null; name.Text = target?.Name ?? ""; goal.Text = target?.Goal ?? ""; }
        Load(); picker.SelectionChanged += (_, _) => Load();
        var feedback = Text("", 12, "#FFC974"); form.Children.Add(feedback);
        form.Children.Add(ActionBtn("保存档案", () =>
        {
            if (!ChangeBook(b => b.Edit(target?.Id, name.Text, goal.Text))) { feedback.Text = syncNote; return; }
            driverFilter = target?.Id ?? drivers.Drivers.Last().Id; runKey = null; window.Close(); Render();
        }, true)); window.ShowDialog();
    }
    void AssignDriver(Drive run)
    {
        var window = DrivingDialog("更正玩家 · 仅写入 GamePilot", out var form);
        var ids = new List<string?> { null, DriverBook.Unknown }; ids.AddRange(drivers.Drivers.Select(d => d.Id));
        var picker = Selection(form, run.Route, new[] { "跟随源记录", "待确认" }.Concat(drivers.Drivers.Select(d => d.Name)), ids.IndexOf(drivers.Overrides.GetValueOrDefault(run.Key)));
        form.Children.Add(ActionBtn("保存归属", () =>
        {
            if (picker.SelectedIndex < 0) return;
            if (ChangeBook(b => b.Assign(run.Key, ids[picker.SelectedIndex]))) { driverFilter = null; runKey = run.Key; }
            window.Close(); Render();
        }, true)); window.ShowDialog();
    }
    async void ImportDrive()
    {
        if (importing) return;
        var file = new Microsoft.Win32.OpenFileDialog { Filter = "驾驶数据|*.csv;*.wrcbin;*.fh5bin|标准驾驶 CSV 或 Rally Pilot samples.csv|*.csv|EA SPORTS WRC|*.wrcbin|Forza Horizon 5|*.fh5bin", Title = "选择驾驶数据" };
        if (file.ShowDialog(this) != true) return;
        var window = DrivingDialog("导入驾驶数据", out var form);
        var available = games.ToList();
        if (!available.Any(g => g.Id == RallyBridge.GameId)) available.Add(new(RallyBridge.GameId, "DiRT Rally 2.0", "", 0, 0));
        if (DrivingSource.FileSource(file.FileName) is { } source) available = [source.Entry];
        var game = Selection(form, "游戏", available.Select(g => g.Name), Math.Max(0, available.FindIndex(g => g.Id == (driveGame ?? RallyBridge.GameId))));
        var players = drivers.Drivers.ToList();
        var driver = Selection(form, "驾驶员", new[] { "待确认" }.Concat(players.Select(d => d.Name)), players.FindIndex(d => d.Id == driverFilter) + 1);
        var track = Input(form, "路线（可选）", 90);
        var context = Input(form, "车辆、路况和辅助设置（留空不作基准对比）", 120);
        form.Children.Add(ActionBtn("读取并保存", () => { if (game.SelectedIndex >= 0) window.DialogResult = true; }, true));
        if (window.ShowDialog() != true) return;
        var g = available[game.SelectedIndex]; var route = track.Text; var ctx = context.Text;
        importing = true;
        try
        {
            var fileName = file.FileName;
            var run = await Task.Run(() => DriveImport.Read(fileName, g, route, ctx));
            if (closing) return;
            if (drivers.Runs.ContainsKey(run.Key)) { syncNote = "该文件已导入，已定位到原记录。"; }
            else if (!ChangeBook(b => { b.Runs[run.Key] = run; if (driver.SelectedIndex > 0) b.Assign(run.Key, players[driver.SelectedIndex - 1].Id); })) return;
            runKey = run.Key; driverFilter = null; driveGame = g.Id;
        }
        catch (Exception e) { syncNote = "导入失败 · " + e.Message; }
        finally { importing = false; if (!closing && page == "驾驶中心") Render(); }
    }
    bool importing;
}
