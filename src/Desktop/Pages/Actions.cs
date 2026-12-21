using System.Windows.Controls.Primitives;
namespace GamePilot;
partial class Shell
{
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
            if(Stats is {} sdk && !g.Running && prefs.Detect && (g.Local || uint.TryParse(g.Id,out _)))
            {
                sdk.Attempt(Feature.LibraryLaunch);
                launches[g.Id]=Environment.TickCount64;
            }
            notice.Text = "已发送启动请求"; _ = Refresh();
        }
        catch (Exception e) { Stats?.Fail(Feature.LibraryLaunch,Failure.Source); Error("无法启动游戏", e); }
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
        ClearCatalog(GameSource.Local); page = "游戏库"; _ = Refresh();
    }
    void Details(Game g)
    {
        if (page == "游戏库") catalogOffset = screen.VerticalOffset;
        else { catalogOffset = 0; catalogPage = 0; }
        selected = g.Id;
        Go("游戏详情");
    }
    static string PermissionText(Manifest info)=>string.Join("、",info.Permissions!.Select(p=>p switch{
        "report.read"=>"读取训练报告路径和文件","library.read"=>"读取游戏库（无安装路径）",
        "session.read"=>"读取当前游戏和会话","signals.publish"=>"发布声明的数据",
        "signal.read.activity.elapsed"=>"读取本次游玩时长",
        "player.preferences"=>"另行授权后读取插件玩家代号和偏好",_=>"读取 "+p
    }));
    void Extensions()
    {
        body.Children.Add(Pair(Text("先在市场完成本机审核，再安装插件和依赖。",14,sub),
            ActionBtn("从本地安装或升级",InstallPackages,true)));
        body.Children.Add(Gap(12));
        foreach(var issue in blockedPlugins)
            body.Children.Add(Text("已阻止 · "+issue,13,"#FFC974"));
        var visible = plugins.Where(PluginMatches).ToList();
        foreach (var plugin in visible)
        {
            var p = plugin.Info; bool active = On(plugin);
            var block = new StackPanel();
            var title = Row(); title.Children.Add(Glyph(p.Id == "Rally" ? "\uE7AD" : "\uEDA2", lime, 21)); title.Children.Add(Text(p.Name, 18, fg, true, 12));
            var tools = Row();
            if (active && p.Id == "Rally" && CanReport()) Append(tools, ActionBtn("查看训练报告", Report));
            var toggle = ActionBtn(active ? "停用" : "启用", () =>
            {
                if (busy) { notice.Text = "正在刷新，请稍后重试"; return; }
                if (active)
                {
                    prefs.Disabled.Add(p.Id);
                    sessions.Players.Revoke(p.Id);
                    prefs.Trusted.Remove(plugin.Proof!.Approval(p.Id));
                }
                else
                {
                    if(!Allowed(plugin)){notice.Text="请到插件市场详情核对本机审核状态";return;}
                    if(PluginDependencies.Problem(plugin,plugins,prefs) is {} problem){notice.Text=problem;return;}
                    if(!plugin.Approved(prefs))
                    {
                        var proof=plugin.Proof!;
                        var prompt=$"{p.Name}  {p.PluginVersion} · {p.Id}\n发布者自述  {p.Publisher}\n公钥 SHA-256\n{proof.Fingerprint}\n\n"+
                            $"声明权限  {string.Join("、",p.Permissions!)}\n{PermissionText(p)}\n\n请从发布者独立渠道核对指纹。第三方插件将在 Windows AppContainer 中运行。确认信任此版本？";
                        if(MessageBox.Show(this,prompt,"信任插件包",MessageBoxButton.YesNo,MessageBoxImage.Warning,
                            MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                        prefs.Trusted.RemoveWhere(x=>x.StartsWith("package-v1:"+p.Id+":",StringComparison.Ordinal));
                        prefs.Trusted.Add(proof.Approval(p.Id));
                    }
                    prefs.Disabled.Remove(p.Id);
                }
                SaveUsagePreference(Feature.PluginEnable,!active && On(plugin)); SyncLive(); _ = Refresh();
            }, !active);
            if (catalog.Contains(plugin)) Append(tools, ActionBtn("卸载", () => Register(plugin)));
            Append(tools, toggle); block.Children.Add(Pair(title, tools)); block.Children.Add(Gap(6)); block.Children.Add(Text(p.Description, 13, sub)); block.Children.Add(Gap(6)); block.Children.Add(Text(Describe(p), 12, sub));
            var proof=plugin.Proof!;
            var safety=Text($"{p.Publisher}  ·  v{p.PluginVersion}  ·  "+(proof.Bundled?"内置完整性已核对":"签名有效 · 指纹 "+proof.Fingerprint[..12])+
                $"  ·  宿主 ≥ {p.MinHost} 且 < {p.MaxHostExclusive}",12,sub);
            safety.ToolTip=$"公钥  {proof.Fingerprint}\n内容  {proof.Digest}\n权限  {string.Join("、",p.Permissions!)}";
            safety.TextWrapping=TextWrapping.Wrap;
            block.Children.Add(Gap(6));block.Children.Add(safety);
            if(!proof.Bundled)
            {
                var release=GamePilot.Core.Marketplace.MarketRelease.From(plugin,GamePilot.Core.Marketplace.ReleaseSource.Installed);
                block.Children.Add(Pair(MarketText(ReviewLabel(release)+"   ·   AppContainer"),
                    ActionBtn("查看审核",()=>{ResetMarket();marketDetail=release.Key;Go("插件市场");})));
            }
            PackageControls(block,plugin);
            if (p.Api == 2)
            {
                var capabilities = new List<string>();
                foreach (var (label, names) in new[] { ("需要", p.Requires), ("可选", p.Optional), ("提供", p.Provides) }) if (names?.Length > 0) capabilities.Add(label + " " + string.Join(", ", names));
                var detail = Text(string.Join("    /    ", capabilities), 12, sub); detail.ToolTip = detail.Text; block.Children.Add(Gap(8)); block.Children.Add(detail);
            }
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
        if (visible.Count == 0) body.Children.Add(Text("没有匹配的插件，请调整筛选或前往插件市场。", 14, sub));
    }
}
