using System.Diagnostics;
using System.Text.Json;
using System.Text;
using GamePilot.Sdk;
namespace GamePilot.Core;
public record Plugin(Manifest Info,string Binary)
{
    public PluginProof? Proof {get;internal init;}
    public string PreferenceId=>Proof?.Namespace(Info.Id)??Info.Id;
    public bool Approved(Preferences prefs)=>Proof!=null &&
        (Proof.Bundled || prefs.Trusted.Contains(Proof.Approval(Info.Id)));
}
public static class Plugins
{
    internal static void FilterEnvironment(ProcessStartInfo start)
    {
        foreach(var key in start.Environment.Keys.Where(k=>k.StartsWith("GP_",StringComparison.OrdinalIgnoreCase)
            || k.Equals("PGPASSWORD",StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
    }
    public static List<Plugin> Discover(string root,IReadOnlyDictionary<string,string>? pins=null,
        Action<string>? blocked=null)
    {
        List<Plugin> list=[];
        if(!Directory.Exists(root))return list;
        foreach(var dir in Directory.GetDirectories(root).Order())
        {
            try
            {
                var package=new PluginPackage(dir);
                var id=package.Info.Id;
                if(id!=Path.GetFileName(dir) || PluginPolicy.Folder(id)!=Path.GetFileName(root))
                    throw new InvalidDataException("插件安装位置与标识不一致");
                list.Add(package.Verify(pins));
            }
            catch(Exception e) when(e is JsonException or IOException or InvalidDataException or UnauthorizedAccessException or
                System.Security.Cryptography.CryptographicException or ArgumentException or NotSupportedException)
            {
                blocked?.Invoke(Path.GetFileName(dir)+" · "+(e is InvalidDataException?e.Message:"无法读取清单或验证签名"));
            }
        }
        return list;
    }
    public static async Task<Result> Run(Plugin plugin, List<Game> games, string report, CancellationToken token, Players.PlayerAccess? access=null,Func<Plugin,bool>? allowLaunch=null)
    {
        if (plugin.Info.Scope == "session") throw new InvalidOperationException();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var ct = deadline.Token;
        var query = plugin.Info.Scope == "report" ? new Query(1, [], report) : new Query(1, games.Select(g => g with { Folder = "" }).ToArray());
        query=query with{Player=access?.Read(plugin.Info)};
        using var proc = new PluginProcess();
        ct.ThrowIfCancellationRequested();
        await Task.Run(()=>proc.Start(plugin,report,allowLaunch,ct),ct);
        query=query with{Report=proc.Report};
        using var reg = ct.Register(() => { try { proc.Kill(); } catch { } });
        try
        {
            var output = new Sessions.BoundedLines(proc.StandardOutput).Next(ct);
            await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(query).AsMemory(), ct);
            proc.StandardInput.Close();
            string line;
            try{line=await output;}catch(EndOfStreamException){throw new InvalidDataException("插件未返回结果");}
            await proc.WaitForExitAsync(ct);
            if (proc.ExitCode != 0 || line == null || line.Length > 65536) throw new InvalidDataException();
            var r = JsonSerializer.Deserialize<Result>(line);
            if (r?.Api != 1 || r.Metrics == null || r.Metrics.Length > 20 || r.Metrics.Any(m => m == null || m.Label == null || m.Value == null) || string.IsNullOrEmpty(r.Summary)) throw new InvalidDataException();
            return r;
        }
        finally { if (!proc.HasExited) try { proc.Kill(); } catch { } }
    }
}
