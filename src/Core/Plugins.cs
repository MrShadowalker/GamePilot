using System.Diagnostics;
using System.Text.Json;
using System.Text;
using GamePilot.Sdk;
namespace GamePilot.Core;
public record Plugin(Manifest Info, string Binary);
public static class Plugins
{
    internal static void FilterEnvironment(ProcessStartInfo start)
    {
        foreach(var key in start.Environment.Keys.Where(k=>k.StartsWith("GP_",StringComparison.OrdinalIgnoreCase)
            || k.Equals("PGPASSWORD",StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
    }
    public static List<Plugin> Discover(string root)
    {
        List<Plugin> list = [];
        if (!Directory.Exists(root)) return list;
        foreach (var dir in Directory.GetDirectories(root).Order())
        {
            try
            {
                var file = Path.Combine(dir, "plugin.json");
                if (!File.Exists(file)) continue;
                var meta = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(file));
                if (meta == null || !CapabilityPlan.Valid(meta) || meta.Id != Path.GetFileName(dir) || meta.Scope is not ("report" or "library" or "session") ||
                   !System.Text.RegularExpressions.Regex.IsMatch(meta.Id, "^[A-Za-z][A-Za-z0-9_-]{0,47}$") || string.IsNullOrEmpty(meta.Name)) continue;
                var binary = Path.Combine(dir, "GamePilot." + meta.Id + ".exe");
                if (File.Exists(binary)) list.Add(new(meta, binary));
            }
            catch (JsonException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return list;
    }
    public static async Task<Result> Run(Plugin plugin, List<Game> games, string report, CancellationToken token, Players.PlayerAccess? access=null)
    {
        if (plugin.Info.Scope == "session") throw new InvalidOperationException();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var ct = deadline.Token;
        var query = plugin.Info.Scope == "report" ? new Query(1, [], report) : new Query(1, games.Select(g => g with { Folder = "" }).ToArray());
        query=query with{Player=access?.Read(plugin.Info)};
        using var proc = new Process
        {
            StartInfo = new(plugin.Binary)
            {
                WorkingDirectory = Path.GetDirectoryName(plugin.Binary)!,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8
            }
        };
        ct.ThrowIfCancellationRequested();
        FilterEnvironment(proc.StartInfo);
        proc.Start();
        using var reg = ct.Register(() => { try { proc.Kill(true); } catch { } });
        try
        {
            proc.BeginErrorReadLine();
            var output = proc.StandardOutput.ReadLineAsync(ct);
            await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(query).AsMemory(), ct);
            proc.StandardInput.Close();
            var line = await output;
            await proc.WaitForExitAsync(ct);
            if (proc.ExitCode != 0 || line == null || line.Length > 65536) throw new InvalidDataException();
            var r = JsonSerializer.Deserialize<Result>(line);
            if (r?.Api != 1 || r.Metrics == null || r.Metrics.Length > 20 || r.Metrics.Any(m => m == null || m.Label == null || m.Value == null) || string.IsNullOrEmpty(r.Summary)) throw new InvalidDataException();
            return r;
        }
        finally { if (!proc.HasExited) try { proc.Kill(true); } catch { } }
    }
}
