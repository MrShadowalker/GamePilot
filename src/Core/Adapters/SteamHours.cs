using Microsoft.Win32;
namespace GamePilot.Core.Adapters;

// Stream only the active user's app counters. Do not retain the rest of localconfig.
public static class SteamHours
{
    public static Dictionary<string, long> ReadActive()
    {
        if (!OperatingSystem.IsWindows() || Library.Steam == "") return [];
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", null) is not int id || id == 0) return [];
            var path = Path.Combine(Library.Steam, "userdata", unchecked((uint)id).ToString(), "config", "localconfig.vdf");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return Parse(reader);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return []; }
    }
    public static Dictionary<string, long> Parse(TextReader input)
    {
        string[] root = ["UserLocalConfigStore", "Software", "Valve", "Steam", "apps"];
        List<string> path = [];
        Dictionary<string, long> result = [];
        string? pending = null;
        while (input.ReadLine() is string line)
        {
            int i = 0;
            while (i < line.Length)
            {
                char c = line[i++];
                if (char.IsWhiteSpace(c)) continue;
                if (c == '/' && i < line.Length && line[i] == '/') break;
                if (c == '{') { if (pending == null || path.Count >= 64) throw new InvalidDataException(); path.Add(pending); pending = null; continue; }
                if (c == '}') { if (path.Count == 0 || pending != null) throw new InvalidDataException(); path.RemoveAt(path.Count - 1); continue; }
                if (c != '"') throw new InvalidDataException();
                int start = i;
                while (i < line.Length && line[i] != '"') { if (line[i] == '\\') i++; i++; }
                if (i >= line.Length) throw new InvalidDataException();
                var token = line[start..i++];
                if (pending == null) { pending = token; continue; }
                if (path.Count == 6 && pending.Equals("Playtime", StringComparison.OrdinalIgnoreCase) &&
                    path.Take(5).SequenceEqual(root, StringComparer.OrdinalIgnoreCase) && uint.TryParse(path[5], out _) &&
                    long.TryParse(token, out var minutes) && minutes >= 0 && minutes <= long.MaxValue / 60)
                    result[path[5]] = minutes * 60;
                pending = null;
            }
        }
        if (path.Count != 0 || pending != null) throw new InvalidDataException();
        return result;
    }
}
