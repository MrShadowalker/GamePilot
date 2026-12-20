using GamePilot.Core.Activity;
using GamePilot.Core.Domains.Driving;
using System.Text.Json;
using GamePilot.Sdk;
using System.Text.RegularExpressions;

namespace GamePilot.Core.Adapters;

public sealed record RallyResult(long Start, string? Name, string? Stage, string? StageName, string? Context, bool Complete, double Time, double Distance)
{
    public string Route => !string.IsNullOrWhiteSpace(StageName) ? StageName : Stage ?? "未知赛段";
}
public sealed record BridgeUpdate(List<Drive> Runs, int Deferred, int Failed, int Analyzed);
public sealed record BridgePulse(string Label, long? Start = null, DrivingSample? Sample = null, long? Received = null);
public sealed class RallyBridge(string reports)
{
    public static readonly Manifest Feed = new("$rally", "Rally Pilot", "", 2, "session", [GameId], ["driving", "rally"], [Topics.Driving]);
    public const string GameId = "690790";
    readonly string root = Path.GetFullPath(Path.Combine(reports, "..", "..", "data"));
    static readonly JsonSerializerOptions json = new() { PropertyNameCaseInsensitive = true };
    sealed record Meta(long Start, string? Stage, string? Reason, long Frames);
    sealed record Heartbeat(bool Active, bool Current, long At, string? Dir, Meta? Last);
    sealed record Style(string? Guess);

    static FileStream Open(string file, long limit)
    {
        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("不读取链接文件");
        var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length <= limit) return stream;
        stream.Dispose(); throw new InvalidDataException("文件超出读取限制");
    }
    static T Read<T>(string file, long limit = 1024 * 1024)
    {
        using var input = Open(file, limit);
        return JsonSerializer.Deserialize<T>(input, json) ?? throw new InvalidDataException();
    }
    public static List<RallyResult> Reports(string file) => Read<List<RallyResult>>(file, 32 * 1024 * 1024)
        .Where(x => x != null && x.Start > 0 && x.Time >= 0 && x.Distance >= 0).OrderByDescending(x => x.Start).ToList();

    bool ValidRoot() => Directory.Exists(root) && Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(reports)))?.Equals("reports", StringComparison.OrdinalIgnoreCase) == true &&
        (File.GetAttributes(root) & FileAttributes.ReparsePoint) == 0;
    static bool SafeDir(string name) => Regex.IsMatch(name, @"\A20\d\d-\d\d-\d\dT\d\d-\d\d-\d\d\.\d{3}Z-[0-9a-fA-F]{8}\z");
    static bool Recoverable(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException;
    public BridgePulse Pulse(long now)
    {
        try
        {
            if (!ValidRoot()) return new("未找到数据目录");
            var s = Read<Heartbeat>(Path.Combine(root, "status.json"));
            if (!s.Active) return new("采集器待机");
            if (s.At < now - 5000 || s.At > now + 1000) return new("心跳过期");
            if (!s.Current || s.Last == null || s.Dir == null) return new("等待赛段");
            var name = Path.GetFileName(s.Dir);
            if (!SafeDir(name)) return new("无法识别当前跑次");
            var dir = Path.Combine(root, name);
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0 || Read<Meta>(Path.Combine(dir, "run.json")).Start != s.Last.Start) return new("等待跑次同步");
            using var csv = Open(Path.Combine(dir, "samples.csv"), long.MaxValue);
            var size = Math.Min(8192, csv.Length);
            csv.Seek(-size, SeekOrigin.End);
            using var reader = new StreamReader(csv);
            var tail = reader.ReadToEnd().Split('\n');
            if (tail.Length < 3) return new("等待完整帧");
            var cells = tail[^2].TrimEnd('\r').Split(',');
            if (cells.Length != 19 || !long.TryParse(cells[0], out long at) || at < now - 3000 || at > now + 1000) return new("等待新帧");
            csv.Position = 0;
            using var first = new StreamReader(csv);
            var header = first.ReadLine();
            var frame = RallyCsv.Read(new StringReader(header + "\n" + tail[^2])).Single().Sample;
            return new("正在采集", s.Last.Start, frame, at);
        }
        catch (Exception e) when (Recoverable(e) || e is InvalidOperationException) { return new("心跳暂不可用"); }
    }
    static string? Known(string? id) => id is "a" or "b" ? id : null;
    public BridgeUpdate Scan(IReadOnlyDictionary<string, Drive> cache, CancellationToken ct = default)
    {
        if (!ValidRoot()) throw new DirectoryNotFoundException("请选择 Rally Pilot 的 reports/training 目录。");
        var report = Path.Combine(reports, "runs.json");
        var map = File.Exists(report) ? Reports(report).GroupBy(x => x.Start).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single()) : [];
        var runs = new List<Drive>();
        int deferred = 0, failed = 0, analyzed = 0;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(dir);
            if (!SafeDir(name)) continue;
            try
            {
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
                var meta = Read<Meta>(Path.Combine(dir, "run.json"));
                if (string.IsNullOrWhiteSpace(meta.Reason)) { deferred++; continue; }
                if (meta.Start is <= 0 or > 253402300799999) throw new InvalidDataException();
                var file = Path.Combine(dir, "samples.csv");
                string Stamp() { var info = new FileInfo(file); return $"{DrivingEngine.Version}/{info.Length}/{info.LastWriteTimeUtc.Ticks}/{meta.Frames}"; }
                var stamp = Stamp();
                var key = "dr2/" + name;
                DrivingMetrics stats;
                if (cache.TryGetValue(key, out var cached) && cached.Stamp == stamp) stats = cached.Stats;
                else
                {
                    using var input = Open(file, 64 * 1024 * 1024);
                    using var reader = new StreamReader(input);
                    stats = DrivingEngine.Analyze(RallyCsv.Read(reader));
                    if (stats.Frames != meta.Frames || stamp != Stamp()) { deferred++; continue; }
                    analyzed++;
                }
                var tag = Path.Combine(dir, "driver.txt");
                string? driver = null, guess = null;
                if (File.Exists(tag))
                {
                    using var label = new StreamReader(Open(tag, 128));
                    driver = Known(label.ReadToEnd().Trim());
                }
                var style = Path.Combine(dir, "style.json");
                if (driver == null && File.Exists(style)) try { guess = Known(Read<Style>(style).Guess); } catch (Exception e) when (Recoverable(e)) { }
                map.TryGetValue(meta.Start, out var entry);
                if (entry?.Name != name) entry = null;
                runs.Add(new(key, GameId, "DiRT Rally 2.0", entry?.Route ?? meta.Stage ?? "未知赛段", entry?.Context, meta.Start, stamp, driver, guess, entry?.Complete == true, stats));
            }
            catch (Exception e) when (Recoverable(e)) { failed++; }
        }
        return new(runs, deferred, failed, analyzed);
    }
}
