using Microsoft.Win32;
using System.Text;
namespace GamePilot.Core.Adapters;

public record Achievement(string Id, string Title, string Description, bool Hidden, bool? Earned);
public static class SteamAchievements
{
    public static List<Achievement> Read(string app)
    {
        if (!OperatingSystem.IsWindows() || !uint.TryParse(app, out _) || Library.Steam == "") return [];
        try
        {
            var folder = Path.Combine(Library.Steam, "appcache", "stats");
            var schema = Load(Path.Combine(folder, $"UserGameStatsSchema_{app}.bin"));
            byte[]? user = null;
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", null) is int id && id != 0)
            {
                var path = Path.Combine(folder, $"UserGameStats_{unchecked((uint)id)}_{app}.bin");
                if (File.Exists(path)) user = Load(path);
            }
            return Parse(app, schema, user);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { return []; }
    }
    static byte[] Load(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (f.Length > 16 * 1024 * 1024) throw new InvalidDataException();
        var data = new byte[f.Length];
        f.ReadExactly(data);
        return data;
    }
    sealed class Values : Dictionary<string, Values>
    {
        public string? Text;
        public int? Number;
        public Values? Get(string key) => this.GetValueOrDefault(key);
        public string Localized(string key) => Get(key)?.Get("schinese")?.Text ?? Get(key)?.Get("english")?.Text ?? Get(key)?.Text ?? "";
    }
    static Values ReadTree(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var reader = new BinaryReader(stream);
        int remaining = 250000;
        string Word()
        {
            int start = (int)stream.Position;
            int end = Array.IndexOf(bytes, (byte)0, start);
            if (end < 0 || end - start > 65536) throw new InvalidDataException();
            stream.Position = end + 1;
            return Encoding.UTF8.GetString(bytes, start, end - start);
        }
        Values Group(int depth)
        {
            if (depth > 20) throw new InvalidDataException();
            var group = new Values();
            while (true)
            {
                var type = reader.ReadByte();
                if (type == 8) return group;
                if (--remaining < 0) throw new InvalidDataException();
                var name = Word();
                group[name] = type switch
                {
                    0 => Group(depth + 1),
                    1 => new() { Text = Word() },
                    2 or 3 or 6 => new() { Number = reader.ReadInt32() },
                    7 or 10 => new() { Text = reader.ReadUInt64().ToString() },
                    _ => throw new InvalidDataException()
                };
            }
        }
        var root = Group(0);
        if (stream.Position != stream.Length) throw new InvalidDataException();
        return root;
    }

    public static List<Achievement> Parse(string app, byte[] schema, byte[]? user)
    {
        List<Achievement> rows = [];
        var definitions = ReadTree(schema).Get(app)?.Get("stats");
        if (definitions == null) return rows;
        Values? cache = null;
        if (user != null)
        {
            try { cache = ReadTree(user).Get("cache"); }
            catch (Exception e) when (e is InvalidDataException or IOException) { }
        }
        foreach (var (key, stat) in definitions)
        {
            if (stat.Get("bits") is not { } bits) continue;
            var group = cache?.Get(key);
            foreach (var (index, bit) in bits)
            {
                if (!int.TryParse(index, out int shift) || shift is < 0 or > 31 || bit.Get("display") is not { } display) continue;
                var title = display.Localized("name");
                var code = bit.Get("name")?.Text ?? $"{key}.{index}";
                bool? earned = cache == null ? null : ((group?.Get("data")?.Number ?? 0) & (1 << shift)) != 0
                    || group?.Get("AchievementTimes")?.Get(index)?.Number > 0;
                rows.Add(new(code, title.Length == 0 ? code : title, display.Localized("desc"),
                    display.Get("hidden")?.Number == 1 || display.Get("hidden")?.Text == "1", earned));
            }
        }
        return rows;
    }
}
