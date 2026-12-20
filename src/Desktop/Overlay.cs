using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
namespace GamePilot;
partial class Shell
{
    readonly Sessions sessions = new();
    readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly DispatcherTimer paint = new() { Interval = TimeSpan.FromMilliseconds(250) };
    Window? overlay;
    string selected = "", lastStrip = "", lastState = "";
    int lastPid = -1;
    string image = "";
    bool scanning;
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out Bounds rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Origin point);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h, int index);
    [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr h, int index, int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
    struct Bounds { public int Left, Top, Right, Bottom; }
    struct Origin { public int X, Y; }
    void StartLive()
    {
        watch.Tick += async (_, _) =>
        {
            if(launches.Count>0) LaunchResults();
            if (busy || scanning || !prefs.Detect || closing) return;
            scanning = true; var list = games;
            try { var live = await Task.Run(() => Detect.Running(list)); if (!busy && list == games && !closing && prefs.Detect)
                {
                    // The stop transition still runs once. Keep polling when idle, without rebuilding sessions.
                    if (live.Count == 0 && !list.Any(g => g.Running)) return;
                    if (Apply(live) || (page == "数据中心" && IsVisible && games.Any(g => g.Running))) Render();
                } }
            catch { notice.Text = "暂时无法读取运行状态"; }
            finally { scanning = false; }
        };
        paint.Tick += (_, _) =>
        {
            visibleHud=0;
            try { DrawLive(); } catch { overlay?.Hide(); }
            if(Stats is {} sdk && hudTime.Sample(visibleHud,Environment.TickCount64))
                sdk.Success(Feature.HudVisible);
        };
        watch.Start();
    }
    void StopLive() { SyncCaptures([]); recorder.Dispose(); Track([]); watch.Stop(); paint.Stop(); overlay?.Close(); sessions.Dispose(); }
    bool Apply(HashSet<string> live)
    {
        if (closing) return false;
        var next = games.Select(g => g with { Running = prefs.Detect && live.Contains(g.Id) }).OrderByDescending(g => g.Running).ThenByDescending(g => g.LastPlayed).ThenBy(g => g.Name).ToList();
        bool changed = !games.SequenceEqual(next); games = next; LaunchResults(); UsageContext(); SyncLive(); return changed;
    }
    void SyncLive()
    {
        if (preview || closing) return;
        if (!prefs.Detect) games = games.Select(g => g with { Running = false }).ToList();
        bool rallyActive=RallyEnabled && games.Any(g => g.Running && Detect.Rally(g) && !prefs.For(g.Id).Off.Contains("Rally"));
        if(rallyActive) ObserveRallySession();
        recorder.Sync(rallyActive);
        SyncCaptures(games);
        Track(games);
        sessions.Sync(games, plugins.Where(On), prefs, DrivingFeed);
        lastPid = -1; lastStrip = "";
        if (games.Any(g => g.Running)) paint.Start();
        else { paint.Stop(); overlay?.Hide(); hudTime.Sample(0,Environment.TickCount64); }
    }
    string SessionSummary(string id)
    {
        var ids = plugins.FirstOrDefault(p => p.Info.Id == id)?.Info.GameIds;
        var active = games.Where(g => g.Running && (ids == null || ids.Contains(g.Id)) && !prefs.For(g.Id).Off.Contains(id)).Select(g => g.Name + "  ·  " + sessions.State(g.Id, id)).ToArray();
        return active.Length == 0 ? "待机    /    在游戏详情中单独设置" : string.Join("     ", active);
    }
    static readonly string[] accents = [lime, "#75D9FF", "#FFC479", "#F5F6FF"];
    static Border Strip(OverlayOptions o, string label)
    {
        var line = Row();
        var color = accents[Math.Clamp(o.Tint, 0, 3)];
        line.Children.Add(Glyph("\uE916", color, 16));
        var content = Text(label, 15, fg, true, 11); content.MaxWidth = 620; content.TextAlignment = TextAlignment.Center;
        line.Children.Add(content);
        var alpha = (int)(Math.Clamp(o.Alpha, 0, 100) * 2.55 + 0.5);
        var result = Box(line, $"#{alpha:X2}10141B", 10, 11);
        var scale = Math.Clamp(o.Scale, 65, 150) / 100d;
        result.LayoutTransform = new ScaleTransform(scale, scale);
        result.HorizontalAlignment = HorizontalAlignment.Center;
        return result;
    }
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(overlay))]
    void EnsureOverlay()
    {
        if (overlay == null)
        {
            overlay = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brush("Transparent"), Topmost = true, ShowInTaskbar = false, ShowActivated = false, Focusable = false, IsHitTestVisible = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight, FontFamily = FontFamily };
            var hwnd = new WindowInteropHelper(overlay).EnsureHandle();
            int flags = GetWindowLongW(hwnd, -20) | 0x08000000 | 0x20 | 0x80;
            SetWindowLongW(hwnd, -20, flags);
            if ((GetWindowLongW(hwnd, -20) & flags) != flags) { overlay.Close(); overlay = null; throw new InvalidOperationException("overlay styles"); }
        }
    }
    long? observedRallyStart;
    nint visibleHud;
    void DrawLive()
    {
        PublishCaptures();
        var state = string.Join("|", plugins.Where(p => p.Info.Scope == "session").Select(p => SessionSummary(p.Info.Id)));
        if (lastState != state) { lastState = state; if (IsVisible && page is "插件中心" or "游戏详情") Render(); }
        if (Stats==null && (!prefs.Hud.Enabled || !games.Any(g => g.Running && Detect.Show(g, prefs)))) { overlay?.Hide(); return; }
        var h = GetForegroundWindow(); GetWindowThreadProcessId(h, out var pid);
        if (pid != lastPid || image.Length == 0) { lastPid = pid; image = Detect.Image(pid); }
        var g = games.FirstOrDefault(g => g.Running && Detect.Matches(g, image));
        if(g!=null) Stats?.Eligible(Feature.HudVisible);
        if (g == null || !Detect.Show(g, prefs) || !GetClientRect(h, out var r) || r.Right < 300 || r.Bottom < 160) { overlay?.Hide(); return; }
        var o = HudPlan.Layout(prefs,g);
        var label = HudText(g, false); Origin pt = new(); if (label.Length == 0 || !ClientToScreen(h, ref pt)) { overlay?.Hide(); return; }
        EnsureOverlay();
        string key = $"{g.Id}|{o.Alpha}|{o.Tint}|{o.Scale}|{label}";
        if (lastStrip != key) { overlay.Content = Strip(o, label); lastStrip = key; overlay.UpdateLayout(); }
        var handle = new WindowInteropHelper(overlay).Handle;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(overlay);
        var child = (FrameworkElement)overlay.Content; child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = (int)Math.Ceiling(child.DesiredSize.Width * dpi.DpiScaleX);
        var height = (int)Math.Ceiling(child.DesiredSize.Height * dpi.DpiScaleY);
        if (height + 56 > r.Bottom || width > r.Right || GetForegroundWindow() != h) { overlay.Hide(); return; }
        var y = o.Position switch { 1 => r.Bottom * 7 / 10 - height / 2, 2 => r.Bottom - height - 28, _ => 26 };
        bool positioned=SetWindowPos(handle, new IntPtr(-1), pt.X + (r.Right - width) / 2, pt.Y + y, width, height, 0x10);
        if (!overlay.IsVisible) overlay.Show();
        if(positioned && overlay.IsVisible && GetForegroundWindow()==h) visibleHud=h;
    }
}
