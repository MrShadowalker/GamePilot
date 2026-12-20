using GamePilot.Core.Activity;
using GamePilot.Core.Adapters;
namespace GamePilot;
partial class Shell
{
    readonly string bookPath = Path.Combine(local, "driving", "drivers.json");
    DriverBook drivers = new();
    string syncNote = "等待同步";
    bool bridgeBusy, bookInvalid, readingPulse;
    BridgePulse pulse = new("等待心跳");
    readonly TextBlock pulseText = Text("", 13, lime, true);
    readonly System.Windows.Threading.DispatcherTimer heartbeat = new() { Interval = TimeSpan.FromSeconds(2) };
    bool RallyEnabled => plugins.Any(p => p.Info.Id == "Rally" && On(p));
    Manifest? DrivingFeed
    {
        get
        {
            var ids = games.Where(g => DrivingSource.For(g) != null && !prefs.For(g.Id).Off.Contains("telemetry")).Select(g => g.Id).ToList();
            if (RallyEnabled) ids.Add(RallyBridge.GameId);
            return ids.Count == 0 ? null : RallyBridge.Feed with { Id = "$driving", GameIds = ids.ToArray() };
        }
    }
    void StartDriving()
    {
        if (preview) return;
        try { drivers = DriverBook.Load(bookPath); }
        catch { bookInvalid = true; syncNote = "档案无法加载，原文件已保护，未覆盖。"; }
        _ = RecoverCaptures();
        heartbeat.Tick += async (_, _) =>
        {
            var lease = sessions.Subscription(RallyBridge.GameId);
            if (lease == null && (page != "驾驶中心" || !IsVisible || WindowState == WindowState.Minimized) || closing || !RallyEnabled || readingPulse) return;
            readingPulse = true;
            try
            {
                var old = pulse;
                var folder = prefs.ReportFolder;
                var fresh = await Task.Run(() => new RallyBridge(folder).Pulse(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
                if (closing || folder != prefs.ReportFolder || !RallyEnabled) return;
                if (lease.HasValue) sessions.Deliver(RallyBridge.GameId, lease.Value, fresh.Sample is { } sample ? [Signal.From(Topics.Driving, sample, sample is { SpeedMps: not null, Throttle: not null, Brake: not null, Steering: not null, StagePositionM: not null } ? SampleQuality.Measured : SampleQuality.Partial)] : []);
                pulse = fresh; UpdatePulse();
                if (old.Start != null && fresh.Start != old.Start && page == "驾驶中心") await SyncDrives();
            }
            finally { readingPulse = false; }
        };
        heartbeat.Start();
    }
    void UpdatePulse()
    {
        if (LiveLabel() is { } live) { pulseText.Text = live; return; }
        if (SelectedNative is { } source) { pulseText.Text = source.Name + " · 采集器待机"; return; }
        pulseText.Text = !RallyEnabled ? "Rally Pilot 已停用" : pulse.Label + (pulse.Start == null ? "" :
            $"    ·    {pulse.Sample?.SpeedMps * 3.6:N0} km/h    油门 {Percent(pulse.Sample?.Throttle)}    制动 {Percent(pulse.Sample?.Brake)}");
    }
    bool ChangeBook(Action<DriverBook> edit)
    {
        if (bookInvalid || closing) return false;
        try
        {
            var copy = new DriverBook { Drivers = [.. drivers.Drivers], Overrides = new(drivers.Overrides), Runs = new(drivers.Runs) };
            edit(copy);
            if (!preview) copy.Save(bookPath);
            drivers = copy;
            return true;
        }
        catch (Exception e) { syncNote = "未保存 · " + e.Message; return false; }
    }
    async Task SyncDrives()
    {
        if (!RallyEnabled) { syncNote = "桥接已关闭，保留本机记录。"; return; }
        if (bridgeBusy || closing || bookInvalid) return;
        var folder = prefs.ReportFolder;
        var snapshot = drivers.Runs;
        bridgeBusy = true;
        try
        {
            var bridge = new RallyBridge(folder);
            var update = await Task.Run(() => bridge.Scan(snapshot, token.Token));
            if (closing || folder != prefs.ReportFolder || !RallyEnabled) return;
            var changed = update.Runs.Where(r => drivers.Runs.GetValueOrDefault(r.Key) != r).ToList();
            if (changed.Count > 0 && !ChangeBook(book => { foreach (var run in changed) book.Runs[run.Key] = run; })) return;
            syncNote = $"DR2 已连接 {update.Runs.Count} 场" + (update.Deferred > 0 ? $" · 暂缓 {update.Deferred}" : "") + (update.Failed > 0 ? $" · 异常 {update.Failed}" : "");
            pulse = await Task.Run(() => bridge.Pulse(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { syncNote = "桥接不可用 · " + e.Message; }
        finally { bridgeBusy = false; if (!closing && page == "驾驶中心") Render(); }
    }
}
