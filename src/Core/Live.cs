using GamePilot.Sdk;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
namespace GamePilot.Core;
public sealed class OverlayOptions
{
    public bool Enabled { get; set; } = true;
    public int Alpha { get; set; } = 55;
    public int Scale { get; set; } = 100;
    public int Position { get; set; } = 0;
    public int Tint { get; set; } = 0;
    public List<string> Order { get; set; } = [];
    public int Columns { get; set; } = 3;
    public HashSet<string> Hidden { get; set; } = ["今日", "累计", "游戏"];
    public bool Clock { get; set; } = true;
    public bool Duration { get; set; } = true;
}
public sealed class Profile
{
    public bool? Hud { get; set; }
    public HashSet<string> Off { get; set; } = [];
}
public static class Detect
{
    public static bool Rally(Game g) => g.Id == "690790" || (g.Local && string.Equals(Path.GetFileName(g.Folder), "dirtrally2.exe", StringComparison.OrdinalIgnoreCase));
    public static bool Show(Game g, Preferences prefs) => prefs.Detect && prefs.Hud.Enabled && (prefs.For(g.Id).Hud ?? !Rally(g));
    public static bool Matches(Game g, string path) => g.Local ? g.Folder.Equals(path, StringComparison.OrdinalIgnoreCase) : path.StartsWith(Path.TrimEndingDirectorySeparator(g.Folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    public static string Image(int pid)
    {
        try { using var proc = Process.GetProcessById(pid); return proc.MainModule?.FileName ?? ""; } catch { return ""; }
    }
    public static HashSet<string> Running(IEnumerable<Game> games)
    {
        HashSet<string> live = [];
        foreach (var g in games) try
            {
                if (g.Local)
                {
                    foreach (var proc in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(g.Folder)))
                        using (proc) { if (Matches(g, Image(proc.Id))) live.Add(g.Id); }
                }
                else if (OperatingSystem.IsWindows() && uint.TryParse(g.Id, out _) && Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\Apps\" + g.Id, "Running", 0) is 1) live.Add(g.Id);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
        return live;
    }
}
public sealed class Sessions : IDisposable
{
    sealed class Job : IDisposable
    {
        readonly CancellationTokenSource stop = new();
        public volatile Result? Latest;
        public Task Completion { get; }
        public Job(Plugin p, Game g) { var ct = stop.Token; Completion = Task.Run(() => Read(p, g, ct)); }
        async Task Read(Plugin p, Game g, CancellationToken ct)
        {
            using var proc = new Process { StartInfo = new(p.Binary) { WorkingDirectory = Path.GetDirectoryName(p.Binary)!, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8 } };
            try
            {
                ct.ThrowIfCancellationRequested(); proc.Start();

                await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new Query(1, [g with { Folder = "" }])).AsMemory(), ct);
                using var forced = new CancellationTokenSource(); using var killer = forced.Token.Register(() => { try { proc.Kill(); } catch { } });
                using var reg = ct.Register(() => { forced.CancelAfter(400); try { proc.StandardInput.Close(); } catch { } });
                var buf = new char[4096]; var line = new StringBuilder(); int pos = 0, end = 0;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    using var timeout = new CancellationTokenSource();
                    using var expired = timeout.Token.Register(() => { try { proc.Kill(); } catch { } });
                    timeout.CancelAfter(5000);
                    while (true) { if (pos == end) { pos = 0; end = await proc.StandardOutput.ReadAsync(buf.AsMemory(), timeout.Token); if (end == 0) throw new InvalidDataException(); } var ch = buf[pos++]; if (ch == '\n') break; if (line.Length >= 65536) throw new InvalidDataException(); line.Append(ch); }
                    var result = JsonSerializer.Deserialize<Result>(line.ToString());
                    if (result?.Api != 1 || string.IsNullOrWhiteSpace(result.Summary) || result.Metrics is not { Length: > 0 and <= 6 } || result.Metrics.Any(m => m?.Label == null || m.Value == null || m.Label.Length > 24 || m.Value.Length > 48)) throw new InvalidDataException();
                    Latest = result; line.Clear();
                }
            }
            catch (Exception) { Latest = null; }
            finally
            {
                try { proc.StandardInput.Close(); await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromMilliseconds(400)); } catch { try { proc.Kill(); await proc.WaitForExitAsync(); } catch { } }
            }
        }
        public void Dispose() { stop.Cancel(); stop.Dispose(); }
    }
    readonly Dictionary<(string game, string plugin), Job> jobs = [];
    public int Count => jobs.Count;
    public Result? Data(string game, string plugin) => jobs.GetValueOrDefault((game, plugin))?.Latest;
    public string State(string game, string plugin) => jobs.TryGetValue((game, plugin), out var job) ? job.Completion.IsCompleted ? "启动失败，重新启用可重试" : job.Latest == null ? "连接中" : "运行中" : "待机";
    public void Sync(IEnumerable<Game> games, IEnumerable<Plugin> enabled, Preferences prefs)
    {
        var wanted = (from g in games where prefs.Detect && g.Running from p in enabled where p.Info.Scope == "session" && (p.Info.GameIds == null || p.Info.GameIds.Contains(g.Id)) && !prefs.For(g.Id).Off.Contains(p.Info.Id) select (g, p)).ToDictionary(x => (x.g.Id, x.p.Info.Id));
        foreach (var key in jobs.Keys.Except(wanted.Keys).ToArray()) { jobs[key].Dispose(); jobs.Remove(key); }
        foreach (var (key, pair) in wanted) if (!jobs.ContainsKey(key)) jobs.Add(key, new Job(pair.p, pair.g));
    }
    public void Dispose() { var pending = jobs.Values.Select(x => x.Completion).ToArray(); foreach (var j in jobs.Values) j.Dispose(); jobs.Clear(); Task.WaitAll(pending, 800); }
}
