global using System;
global using System.IO;
global using System.Linq;
global using System.Collections.Generic;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Diagnostics;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using System.Windows.Media.Imaging;
global using GamePilot.Core;
global using GamePilot.Sdk;
global using Forms = System.Windows.Forms;
using System.Runtime.InteropServices;

namespace GamePilot;
static class Program
{
    internal static readonly string DataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GamePilot");
    static void RecoverData(Exception ex)
    {
        if (MessageBox.Show("启动失败，已保留原文件。是否从可信备份恢复并重启？\n" + ex.Message,
            "GamePilot",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "GamePilot (*.gpbackup)|*.gpbackup",
            InitialDirectory = Path.Combine(DataRoot,"backups") };
        if (dialog.ShowDialog() != true) return;
        try
        {
            LocalStore.Recover(DataRoot,dialog.FileName);
            UpdateHandoff.Launch(Environment.ProcessPath!,"--restored",Environment.ProcessId.ToString()).Dispose();
        }
        catch (Exception error) { MessageBox.Show(error.Message,"恢复未完成"); }
    }
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 4 && args[0] == "--apply") return UpdateHandoff.Run(args);
        if (args.Length >= 2 && args[0] == "--restored")
        {
            try { using var old = Process.GetProcessById(int.Parse(args[1])); old.WaitForExit(15000); }
            catch (ArgumentException) { }
        }
        bool preview = args.Contains("--preview");
        const string updateSignal = @"Local\GamePilot.Check.v01";
        using var gate = new Mutex(true, preview ? null : @"Local\GamePilot.Desktop.v01", out bool first);
        if (!first)
        {
            try { using var existing = EventWaitHandle.OpenExisting(args.Contains("--check-updates") ? updateSignal : args.Contains("--driving") ? @"Local\GamePilot.Driving.v01" : @"Local\GamePilot.Show.v01"); existing.Set(); } catch { }
            return 0;
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var check = new EventWaitHandle(false,EventResetMode.AutoReset,preview ? null : updateSignal);
        using var wake = new EventWaitHandle(false, EventResetMode.AutoReset, preview ? null : @"Local\GamePilot.Show.v01");
        using var driving = new EventWaitHandle(false, EventResetMode.AutoReset, preview ? null : @"Local\GamePilot.Driving.v01");
        Shell ui;
        try { ui = new Shell(preview); }
        catch (Exception ex)
        {
            if (preview) throw;
            if (!args.Contains("--updated")) RecoverData(ex);
            return 1;
        }
        if (preview)
        {
            app.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    if(args is ["--preview",var folder,"--package",var package])ui.PreviewPackage(folder,package);
                    else await ui.Preview(args[1], args.Contains("--local-view"));
                    app.Shutdown(0);
                }
                catch (Exception e) { File.WriteAllText(Path.Combine(args[1], "preview-error.log"), e.ToString()); app.Shutdown(1); }
            });
        }
        else
        {
            ThreadPool.RegisterWaitForSingleObject(check, (_, _) => app.Dispatcher.BeginInvoke(ui.RequestCheck), null, -1, false);
            ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => app.Dispatcher.BeginInvoke(ui.Reveal), null, -1, false);
            ThreadPool.RegisterWaitForSingleObject(driving, (_, _) => app.Dispatcher.BeginInvoke(ui.OpenDriving), null, -1, false);
            ui.Start(args.Contains("--check-updates") ? ["--tray"] : args);
        }
        return app.Run();
    }
}
partial class Shell : Window
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    const string bg = "#101216", side = "#15181D", card = "#1B1F25", hover = "#272E36", sub = "#A1ABB7", fg = "#F4F6FA", lime = "#BEF36A", dim = "#30363D";
    static readonly string home = AppContext.BaseDirectory;
    static readonly string local = Program.DataRoot;
    readonly LocalStore? store;
    readonly bool preview;
    readonly List<Plugin> plugins;
    readonly List<string> blockedPlugins=[];
    static Dictionary<string,string> BuiltinIndex()
    {
        using var stream=typeof(Shell).Assembly.GetManifestResourceStream("GamePilot.PluginIndex");
        return stream==null?new():System.Text.Json.JsonSerializer.Deserialize<Dictionary<string,string>>(stream)??new();
    }
    readonly Dictionary<string, Result> results = [];
    readonly ArtworkCache images = new();
    readonly StackPanel nav = new(), body = new();
    readonly ScrollViewer screen = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly TextBlock foot = Text("", 12, sub), notice = Text("", 12, lime);
    readonly System.Windows.Threading.DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(18) };
    Preferences prefs = new();
    List<Game> games = [];
    Forms.NotifyIcon? tray;
    CancellationTokenSource token = new();
    string page = "首页", filter = "", warning = "";
    bool closing, busy;
    public Shell(bool test)
    {
        preview = test;
        var pins=BuiltinIndex();
        plugins=Plugins.Discover(Path.Combine(home,"plugins"),pins,blockedPlugins.Add);
        catalog=Plugins.Discover(Path.Combine(home,"catalog"),pins,blockedPlugins.Add);
        Title = "GamePilot"; Background = Brush(bg); Foreground = Brush(fg); FontFamily = ChineseFace;
        Width = Math.Min(1320, SystemParameters.WorkArea.Width * .94); Height = Math.Min(900, SystemParameters.WorkArea.Height * .94);
        MinWidth = 960; MinHeight = 640; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true; TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        if (!test || File.Exists(Path.Combine(local, LocalStore.Filename)))
        {
            store = new LocalStore(local, test);
            var snapshot = store.Read();
            prefs = snapshot.Settings;
            drivers = snapshot.Drivers;
        }
        else prefs = Preferences.Load(Path.Combine(local,"settings.json"));
        if(!test) usage=new Usage(Path.Combine(local,"analytics"));
        InitData(); InitPluginStore(); if(!preview)InitReviews(); StartDriving();
        var shell = new DockPanel(); Content = shell;
        var ico = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)!;
        sidebar.Child = rail;
        DockPanel.SetDock(sidebar, Dock.Left);
        shell.Children.Add(sidebar);
        SetAppearance(prefs.Glitch,false);
        var main = new DockPanel { Margin = new Thickness(32, 22, 29, 10) };
        screen.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = System.Windows.Markup.XamlReader.Parse("""
  <Style TargetType="ScrollBar" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
   <Setter Property="Width" Value="8"/><Setter Property="Template"><Setter.Value>
    <ControlTemplate TargetType="ScrollBar">
     <Track x:Name="PART_Track" IsDirectionReversed="True">
      <Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand" Opacity="0"/></Track.DecreaseRepeatButton>
      <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="#49525F" CornerRadius="4" Margin="1"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
      <Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand" Opacity="0"/></Track.IncreaseRepeatButton>
     </Track>
    </ControlTemplate>
   </Setter.Value></Setter>
  </Style>
  """);
        screen.Content = body; body.Margin = new Thickness(0, 0, 8, 12);
        main.Children.Add(screen); shell.Children.Add(main);
        PreviewKeyDown += LibraryKeys;
        if (test) return;
        SourceInitialized += (_, _) => { try { int value = 1; DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle, 20, ref value, 4); } catch { } };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("打开 GamePilot", null, (_, _) => Reveal());
        menu.Items.Add("游戏库", null, (_, _) => { Reveal(); Go("游戏库"); });
        menu.Items.Add("刷新游戏库", null, async (_, _) => await Refresh());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 GamePilot", null, (_, _) => Quit());
        tray = new Forms.NotifyIcon { Text = "GamePilot · 本地游戏助手", Icon = ico, Visible = true, ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => Reveal();
        Closing += (_, e) => { if (!closing && prefs.Tray) { e.Cancel = true; Hide(); } else Cleanup(); };
        Closed += (_, _) => Application.Current.Shutdown();
        Loaded += async (_, _) =>
        {
            await Refresh();
            if (closing) return;
            if (updateArgs != null)
            {
                UpdateLayout();
                UpdateHandoff.Ready(updateArgs);
                notice.Text = $"已更新至 v{ReleaseFeed.Current}";
            }
            timer.Start(); StartLive(); BeginUpdates(); StartCatalogSync();
        };
        timer.Tick += async (_, _) =>
        {
            if (!IsVisible || WindowState == WindowState.Minimized || busy) return;
            await UpdateSteam();
            var manual = prefs.Manual.ToList();
            List<Game> fresh;
            try { fresh = await Task.Run(() => Library.Scan(Library.Steam, manual)); } catch { return; }
            if (page == "驾驶中心") await SyncDrives();
            if (!fresh.Select(x => x with { Running = false }).OrderBy(x => x.Id).SequenceEqual(games.Select(x => x with { Running = false }).OrderBy(x => x.Id)) || LastReport() != reportStamp) await Refresh();
        };
    }
    void Cleanup() { EndLab(); closing = true; catalogTimer.Stop(); heartbeat.Stop(); StopLive(); timer.Stop(); token.Cancel(); if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; } }
    void Quit() { closing = true; Close(); }
    public void Start(string[] args)
    {
        if (args.Contains("--hidden-achievements")) { page = "成就攻略"; achievementFilter = 3; }
        labAvailable=args.Contains("--analytics-lab");
        if (args.Contains("--stats")) page = "数据中心";
        if (args.Contains("--driving")) page = "驾驶中心";
        if (args.Contains("--tray")) { ShowActivated = false; ShowInTaskbar = false; Loaded += (_, _) => { Hide(); ShowInTaskbar = true; ShowActivated = true; }; }
        if (args.Contains("--rollback")) { warning = "新版启动失败，已恢复旧版。"; rollback = true; }
        if (args.Contains("--restored")) { page = "设置"; settingsArea = SettingsArea.Storage; notice.Text = "备份已恢复"; }
        if (args.Contains("--updated")) updateArgs = args;
        Show();
    }
    public void OpenDriving() { Navigate("驾驶中心"); if (!IsVisible || WindowState == WindowState.Minimized) Reveal(); }
    public void Reveal() { Show(); WindowState = WindowState.Normal; Activate(); _ = Refresh(); }
    void Save() { if (preview) return; try { store!.Save(prefs); } catch (Exception e) { Error("未能保存偏好设置", e); } }
    void Error(string message, Exception e) { if (!preview) MessageBox.Show(this, message + "\n" + e.Message, "GamePilot", MessageBoxButton.OK, MessageBoxImage.Warning); }
    void Go(string name) { bool changed = page != name; page = name; screen.ScrollToTop(); Render(); if (changed) EnterPage(); if (name == "驾驶中心" && !preview) _ = SyncDrives(); }
    bool On(Plugin p) => Allowed(p) && !prefs.Disabled.Contains(p.Info.Id) && p.Approved(prefs) && PluginDependencies.Problem(p,plugins,prefs)==null;
    DateTime reportStamp;
    DateTime LastReport() { try { return File.GetLastWriteTimeUtc(Path.Combine(prefs.ReportFolder, "runs.json")); } catch { return DateTime.MinValue; } }
    async Task Refresh()
    {
        if (busy) return;
        busy = true; foot.Text = "正在读取本地游戏…"; var ct = token.Token;
        try
        {
            var manual = prefs.Manual.ToList();
            await UpdateSteam();
            games = await Task.Run(() => Library.Scan(Library.Steam, manual));
            if (!preview && !closing) { Apply(prefs.Detect ? await Task.Run(() => Detect.Running(games)) : []); }
            if (!preview && page == "驾驶中心") await SyncDrives();
            results.Clear();
            var report = Path.Combine(prefs.ReportFolder, "runs.json"); reportStamp = LastReport();
            await Task.WhenAll(plugins.Where(p => On(p) && p.Info.Scope != "session").Select(async p =>
            {
                using var request=CancellationTokenSource.CreateLinkedTokenSource(ct);
                queries[p.Info.Id]=request;
                try
                {
                    var result=await Plugins.Run(p,games,report,request.Token,sessions.Players,Allowed);
                    if(!request.IsCancellationRequested && On(p)){results[p.Info.Id]=result;FirstPluginResponse(p,true);}
                }
                catch
                {
                    if(!request.IsCancellationRequested)
                    {
                        results[p.Info.Id]=new(1,"读取或隔离启动失败，请检查插件与运行环境",[]);
                        FirstPluginResponse(p,false);
                    }
                }
                finally{queries.Remove(p.Info.Id);}
            }));
        }
        catch (Exception e) { warning = "读取失败：" + e.Message; }
        finally { busy = false; foot.Text = $"v{ReleaseFeed.Current}    /    " + games.Count + " 款游戏"; if (!ct.IsCancellationRequested) Render(); }
    }
    static bool HasLabel(DependencyObject root, string label)
    {
        if (root is TextBlock text && text.Text == label) return true;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            if (HasLabel(child, label)) return true;
        return false;
    }
    public async Task Preview(string folder, bool localView)
    {
        Directory.CreateDirectory(folder);
        if (localView)
        {
            history = store == null ? PlayHistory.Open(Path.Combine(local, "playtime.json")) : PlayHistory.Open(store);
            if (store == null) drivers = GamePilot.Core.Activity.DriverBook.Load(bookPath);
            foreach (var p in catalog.Where(p => prefs.Installed.Contains(p.Info.Id) && plugins.All(q => q.Info.Id != p.Info.Id))) plugins.Add(p);
        }
        else { prefs = new Preferences(); SetAppearance(false,false); }
        await Refresh(); await SyncDrives();
        selected = games.FirstOrDefault(g => g.Id == "690790")?.Id ?? games.FirstOrDefault()?.Id ?? "";
        foreach (var item in new[] { "首页", "游戏库", "游戏库末页", "游戏详情", "非驾驶详情", "驾驶中心", "数据中心", "成就攻略", "本地攻略", "隐藏成就", "插件市场", "插件详情", "开发者主页", "窄屏市场", "HUD 管理", "插件中心", "设置", "账号设置", "账号资料设置", "外观设置", "游戏与插件设置", "数据与存储设置", "隐私设置", "隐私统计设置", "软件更新设置", "故障外观设置", "故障首页", "故障详情", "窄屏首页", "窄屏详情" })
        {
            if(item is "插件详情" or "开发者主页" or "窄屏市场")
            {
                ResetMarket();
                if(item=="插件详情"){
                    marketDetail="GamePilot/Break";
                    prefs.PluginShelf.Rate(marketDetail,4);
                    prefs.PluginShelf.Favorites.Add(marketDetail);
                }
                if(item=="开发者主页")marketPublisher="GamePilot";
                Go("插件市场");
                if(item=="插件详情" && !HasLabel(body,"兼容性与权限"))throw new Exception("Missing plugin details");
            }
            else if (item.EndsWith("设置"))
            {
                SetAppearance(item.StartsWith("故障"),false);
                var section=SettingsSections.FirstOrDefault(x=>item.Contains(x.Name));
                usageDemo=item=="隐私统计设置";
                previewProfile=item=="账号资料设置";
                OpenSettings(section.Area);
                previewProfile=false;
                if (HasLabel(body,"GamePilot 账号") != (section.Area == SettingsArea.Account) ||
                    HasLabel(rail,"极光") || HasLabel(rail,"故障") ||
                    HasLabel(body,"隐私与使用统计") != (section.Area == SettingsArea.Privacy) ||
                    HasLabel(body,"界面主题") != (section.Area == SettingsArea.Appearance) ||
                    HasLabel(body,"备份与恢复") != (section.Area == SettingsArea.Storage) ||
                    HasLabel(body,"自动安装并重启") != (section.Area == SettingsArea.Updates) ||
                    HasLabel(body,"自动识别游戏") != (section.Area == SettingsArea.Games) ||
                    HasLabel(body,"退出 GamePilot") != (section.Area == SettingsArea.General))
                    throw new InvalidOperationException("Settings route: "+item);
            }
            else if (item.StartsWith("故障") || item.StartsWith("窄屏"))
            {
                SetAppearance(item.StartsWith("故障"),false);
                Go(item.EndsWith("首页") ? "首页" : "游戏详情");
            }
            else if (item == "非驾驶详情")
            {
                var other = games.FirstOrDefault(g => g.Id == "2215430") ?? games.FirstOrDefault(g => !GamePilot.Core.Adapters.DrivingSource.Supports(g));
                if (other == null) continue;
                Details(other);
                if (HasLabel(body, "驾驶中心")) throw new InvalidOperationException("Unrelated driving entry");
            }
            else if (item == "本地攻略")
            {
                var first = achievements.Take(12).FirstOrDefault(a => Visible(a) && book?.Tips.ContainsKey(a.Id) == true);
                if (first == null) continue;
                expanded.Add(first.Id);
                Go("成就攻略");
                expanded.Clear();
            }
            else if (item == "隐藏成就") { achievementFilter = 3; Go("成就攻略"); achievementFilter = 0; }
            else Go(item == "游戏库末页" ? "游戏库" : item);
            if (HasLabel(nav, "驾驶中心") != prefs.PinDriving || HasLabel(nav, "插件市场")) throw new InvalidOperationException("Unexpected navigation");
            await Task.WhenAll(pendingArt);
            pendingArt.Clear();
            var root = (FrameworkElement)Content;
            int width = item.StartsWith("窄屏") || item.EndsWith("设置") ? 960 : 1280;
            root.Width = width; root.Height = 840; var size = new Size(width, 840);
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
            if (item == "游戏库末页") { screen.ScrollToBottom(); root.UpdateLayout(); }
            var frame = new RenderTargetBitmap(width, 840, 96, 96, PixelFormats.Pbgra32);


            frame.Render(root);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(frame));
            using var stream = File.Create(Path.Combine(folder, item + ".png")); png.Save(stream);
        }
        File.WriteAllLines(Path.Combine(folder, "artwork.txt"), games.Select(g =>
            $"{g.Id}  {g.Name}  {Decode(g,"library_header")?.UriSource?.Segments.LastOrDefault() ?? "MISSING"}"));
        if (localView) return;
        await CheckPageChanges(folder);
        CheckCatalogLayout();
        CheckAchievementPrivacy();
        prefs.PinDriving = prefs.PinAchievements = true;
        Go("驾驶中心");
        if (!HasLabel(nav, "驾驶中心") || !HasLabel(nav, "成就攻略")) throw new InvalidOperationException("Missing shortcuts");
        prefs.PinDriving = prefs.PinAchievements = false;
        pluginSearch = "驾驶";
        if (!plugins.Where(PluginMatches).Any(p => p.Info.Id == "Rally") || plugins.Where(PluginMatches).Any(p => p.Info.Id == "Storage")) throw new InvalidOperationException("Plugin search");
        pluginSearch = "";
        if (games.Count > 0)
        {
            var first = games[0];
            Go("游戏库");
            Star(first).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (!prefs.Stars.Contains(first.Id)) throw new InvalidOperationException("Favorite failed");
            prefs.Catalog.Favorites = true; Go("游戏库");
            if (((System.Windows.Controls.Primitives.UniformGrid)body.Children[^1]).Children.Count != 1) throw new InvalidOperationException("Filter failed");
            filter = Guid.NewGuid().ToString("N"); Go("游戏库");
            if (((System.Windows.Controls.Primitives.UniformGrid)body.Children[^1]).Children.Count != 0) throw new InvalidOperationException("Search failed");
            prefs.Catalog.ClearFilters(); filter = ""; prefs.Stars.Clear();
        }
        prefs.Disabled.Add("Rally"); Go("插件中心"); await Refresh();
        if (results.ContainsKey("Rally")) throw new InvalidOperationException("Disable failed");
        prefs.Disabled.Clear(); await Refresh();
        Go("插件市场"); foreach (var p in catalog) { Register(p); if (!plugins.Contains(p) || !On(p)) throw new Exception("Install"); Register(p); if (plugins.Contains(p) || prefs.Installed.Contains(p.Info.Id)) throw new Exception("Uninstall"); }
        EnsureOverlay();
        if (overlay.IsVisible || overlay.ShowActivated || overlay.IsHitTestVisible) throw new Exception("overlay focus");
        overlay.Close(); overlay = null;
        File.WriteAllLines(Path.Combine(folder, "checks.txt"), new[] { games.Count + " games" }.Concat(results.Select(p => p.Key + " " + p.Value.Summary)));
    }
}
