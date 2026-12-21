using System.Text.RegularExpressions;
using System.Text.Json;
using Microsoft.Win32;
using GamePilot.Sdk;
namespace GamePilot.Core;

public class Preferences
{
    public bool Glitch { get; set; }
    public bool ReduceMotion { get; set; }
    public bool CheckUpdates { get; set; } = true;
    public bool DownloadUpdates { get; set; }
    public bool InstallUpdates { get; set; }
    public bool PreviewChannel { get; set; }
    public bool PinDriving { get; set; }
    public bool PinAchievements { get; set; }
    public CatalogQuery Catalog { get; set; } = new();
    public HashSet<string> Installed { get; set; } = [];
    public bool Detect { get; set; } = true;
    public OverlayOptions Hud { get; set; } = new();
    public Dictionary<string, Profile> Profiles { get; set; } = [];
    public Profile For(string id) => Profiles.TryGetValue(id, out var value) ? value : Profiles[id] = new();
    public List<Game> Manual { get; set; } = [];
    public HashSet<string> Stars { get; set; } = [];
    public Marketplace.MarketShelf PluginShelf {get;set;}=new();
    public HashSet<string> Disabled { get; set; } = [];
    public HashSet<string> Trusted { get; set; } = []; public bool Tray { get; set; } = true;
    public string ReportFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "workSpace", "RallyPilot", "reports", "training");
    public static Preferences Load(string file)
    {
        if (!File.Exists(file)) return new();
        return Validate(JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file)));
    }
    public static Preferences Validate(Preferences? p)
    {
        if (p == null || p.Manual?.Any(g => g == null || string.IsNullOrEmpty(g.Id) || g.Name == null) == true) throw new InvalidDataException();
        p.Catalog ??= new();
        (p.PluginShelf??=new()).Validate();
        if (p.Installed == null || p.Hud?.Hidden == null || p.Profiles == null || p.Profiles.Values.Any(x => x?.Off == null || x.Layout is { Hidden:null }) || p.Manual == null || p.Stars == null || p.Trusted == null || p.Disabled == null || p.ReportFolder == null) throw new InvalidDataException();
        return p;
    }
    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, file, true);
    }
}
public static class Library
{
    public static string Steam => OperatingSystem.IsWindows() ? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string ?? "" : "";
    static IEnumerable<string> Files(string folder, string mask)
    {
        try { return Directory.GetFiles(folder, mask); } catch { return []; }
    }
    public static List<Game> Scan(string steam, IEnumerable<Game> manual)
    {
        var result = new Dictionary<string, Game>();
        if (!string.IsNullOrEmpty(steam))
        {
            var libs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(steam) };
            var config = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(config))
            {
                foreach (Match m in Regex.Matches(File.ReadAllText(config), "\"path\"\\s+\"([^\"]+)\""))
                {
                    var p = m.Groups[1].Value.Replace(@"\\", @"\");
                    if (Path.IsPathFullyQualified(p) && !p.StartsWith(@"\\")) libs.Add(Path.GetFullPath(p));
                }
            }
            foreach (var folder in libs) foreach (var file in Files(Path.Combine(folder, "steamapps"), "appmanifest_*.acf"))
                {
                    try
                    {
                        var raw = File.ReadAllText(file);
                        string Get(string k) => Regex.Match(raw, "\"" + k + "\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase).Groups[1].Value;
                        long Number(string k) => long.TryParse(Get(k), out var value) ? value : 0;
                        var id = Get("appid"); var dir = Get("installdir"); var name = Get("name");
                        if (!uint.TryParse(id, out _) || id == "228980" || id == "431960" || string.IsNullOrWhiteSpace(name) || dir.Length == 0 || dir != Path.GetFileName(dir) || dir is "." or "..") continue;
                        var install = Path.Combine(folder, "steamapps", "common", dir);
                        if (!Directory.Exists(install) || (Number("StateFlags") & 4) == 0) continue;
                        var active = OperatingSystem.IsWindows() && Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\Apps\" + id, "Running", 0) is 1;
                        result[id] = new(id, name, install, Number("SizeOnDisk"), Math.Clamp(Number("LastPlayed"), 0, 253402300799), active);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
        }
        foreach (var g in manual.Where(g => g.Local && g.Id.StartsWith("local-"))) result[g.Id] = g;
        return result.Values.OrderByDescending(g => g.Running).ThenByDescending(g => g.LastPlayed).ThenBy(g => g.Name).ToList();
    }
    public static IEnumerable<string> ArtworkCandidates(string steam, string id, bool hero)
    {
        if (!uint.TryParse(id, out _) || string.IsNullOrWhiteSpace(steam)) return [];
        var root = Path.Combine(steam, "appcache", "librarycache");
        string[] names = hero
            ? ["library_hero", "library_header", "header", "library_capsule", "library_600x900"]
            : ["library_header", "header", "library_hero", "library_capsule", "library_600x900"];
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2,
            IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try
        {
            var folder = Path.Combine(root, id);
            var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*", options) : [];
            var legacy = Directory.Exists(root) ? Directory.GetFiles(root, id + "_*") : [];
            var candidates = new List<(string Path, int Kind, int Language)>();
            foreach (string file in files.Concat(legacy))
            {
                if (Path.GetExtension(file).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png")) continue;
                var stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                if (stem.StartsWith(id + "_")) stem = stem[(id.Length + 1)..];
                if (stem.Contains("_blur")) continue;
                int rank = Array.FindIndex(names, n => stem == n || stem.StartsWith(n + "_", StringComparison.Ordinal));
                if (rank < 0) continue;
                int language = stem.EndsWith("_schinese") ? 0 : stem == names[rank] ? 1 : 2;
                candidates.Add((file, rank, language));
            }
            return candidates.OrderBy(c => c.Kind).ThenBy(c => c.Language).ThenBy(c => c.Path, StringComparer.Ordinal).Select(c => c.Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
