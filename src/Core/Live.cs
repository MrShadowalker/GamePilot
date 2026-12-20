using GamePilot.Sdk;
using System.Diagnostics;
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
    public bool AchievementProgress { get; set; }
    public bool Weekly { get; set; }
    public bool TodaySessions { get; set; }
    public bool Clock { get; set; } = true;
    public bool Duration { get; set; } = true;
}
public sealed class Profile
{
    public bool? Hud { get; set; }
    public OverlayOptions? Layout { get; set; }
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
