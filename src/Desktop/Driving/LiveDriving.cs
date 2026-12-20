using GamePilot.Core.Adapters;
using System.Net.Sockets;

namespace GamePilot;

partial class Shell
{
    readonly Dictionary<string, DrivingCapture> captures = [];
    readonly Dictionary<string, string> failures = [];
    readonly HashSet<string> importingFiles = [];
    static string CaptureFolder(DrivingSource s) => Path.Combine(local, "driving", "captures", s.Id);
    DrivingCapture.Snapshot? NativeSnapshot(Game g) => DrivingSource.For(g) is { } s ? captures.GetValueOrDefault(s.Id)?.Latest : null;

    void SyncCaptures(IEnumerable<Game> list)
    {
        var active = list.Where(g => g.Running && !prefs.For(g.Id).Off.Contains("telemetry"))
            .Select(DrivingSource.For).OfType<DrivingSource>().Distinct().ToArray();
        foreach (var id in captures.Keys.Concat(failures.Keys).Except(active.Select(s => s.Id)).ToArray())
        {
            if (captures.Remove(id, out var old)) old.Dispose();
            failures.Remove(id);
        }
        foreach (var source in active)
        {
            if (captures.ContainsKey(source.Id) || failures.ContainsKey(source.Id)) continue;
            try
            {
                captures[source.Id] = new(source, CaptureFolder(source), file =>
                {
                    if (!Dispatcher.HasShutdownStarted) Dispatcher.InvokeAsync(() => IndexCapture(source, file, true));
                });
            }
            catch (SocketException) { failures[source.Id] = $"端口 {source.Port} 不可用，请释放后重新开启采集"; }
        }
    }

    async Task RecoverCaptures()
    {
        foreach (var source in new[] { DrivingSource.Wrc, DrivingSource.Horizon })
        {
            var root = CaptureFolder(source);
            if (!Directory.Exists(root)) continue;
            try
            {
                var files = await Task.Run(() => Directory.GetFiles(root, "*" + source.Extension));
                foreach (var path in files)
                {
                    if (closing) return;
                    if (!File.Exists(path + ".indexed")) await IndexCapture(source, path);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { syncNote = "采集目录无法访问"; }
        }
    }

    async Task IndexCapture(DrivingSource source, string file, bool fresh=false)
    {
        if (closing || !importingFiles.Add(file)) return;
        var ticket=fresh ? Stats?.Generation : null;
        try
        {
            var run = await Task.Run(() => DriveImport.Read(file, source.Entry,
                source == DrivingSource.Wrc ? "WRC 赛段片段" : "地平线 5 驾驶片段", null));
            if (closing) return;
            bool known=drivers.Runs.ContainsKey(run.Key);
            bool saved=known || ChangeBook(b => b.Runs.Add(run.Key, run));
            if(!known && Stats is {} sdk && sdk.Generation==ticket && run.Started>=sdk.Since.ToUnixTimeMilliseconds())
            {
                if(saved) sdk.Success(Feature.CaptureReady);
                else sdk.Fail(Feature.CaptureReady,Failure.Storage);
            }
            if(saved) File.WriteAllText(file + ".indexed", run.Key);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        { syncNote = "原始片段已保留，未入档 · " + e.Message; }
        finally { importingFiles.Remove(file); if (page == "驾驶中心" && !closing) Render(); }
    }

    static void AddTelemetry(Dictionary<string, string> values, DrivingSample sample)
    {
        if (sample.SpeedMps != null) values["车速"] = $"{sample.SpeedMps * 3.6:F0} km/h";
        if (sample.Throttle != null) values["油门"] = $"{sample.Throttle:P0}";
        if (sample.Brake != null) values["制动"] = $"{sample.Brake:P0}";
        if (sample.Steering is double s) values["转向"] = Math.Abs(s) < .01 ? "中" : (s < 0 ? "左" : "右") + Math.Abs(s).ToString("P0");
        if (sample.StagePositionM is double metres) values["赛段距离"] = $"{metres / 1000:F2} km";
    }
    void PublishCaptures()
    {
        if (page == "驾驶中心" && IsVisible && (captures.Count + failures.Count > 0)) UpdatePulse();
        foreach (var game in games.Where(g => g.Running && DrivingSource.For(g) != null))
            if (sessions.Subscription(game.Id) is Guid lease)
                sessions.Deliver(game.Id, lease, NativeSnapshot(game)?.Frame is { } frame
                    ? [Signal.From(Topics.Driving, frame.Sample, frame.Sample.StagePositionM == null ? SampleQuality.Partial : SampleQuality.Measured)] : []);
    }
    string? LiveLabel()
    {
        foreach (var s in new[] { DrivingSource.Wrc, DrivingSource.Horizon })
        {
            if (driveGame != null && driveGame != s.Id) continue;
            if (failures.TryGetValue(s.Id, out var error)) return s.Name + " · " + error;
            if (!captures.TryGetValue(s.Id, out var capture)) continue;
            var latest = capture.Latest;
            return $"{s.Name} · {latest.State}" + (latest.Frame is { } f ? $"   {f.Sample.SpeedMps * 3.6:F0} km/h   油门 {f.Sample.Throttle:P0}   制动 {f.Sample.Brake:P0}" : $" · UDP {s.Port}");
        }
        return null;
    }
    void TelemetryLine(Game game, DrivingSource source)
    {
        var off = prefs.For(game.Id).Off;
        var detail = failures.GetValueOrDefault(source.Id) ?? NativeSnapshot(game)?.State ?? "游戏运行时接收，结束后自动归档";
        Line($"驾驶遥测    ·    127.0.0.1:{source.Port}", detail + (source == DrivingSource.Wrc ? "    /    wrc · session_update" : "    /    Data Out · Dash"),
            Choice(["自动", "关闭"], off.Contains("telemetry") ? 1 : 0, i => { if (i == 1) off.Add("telemetry"); else off.Remove("telemetry"); }));
    }
}
