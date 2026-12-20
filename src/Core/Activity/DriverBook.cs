using GamePilot.Core.Domains.Driving;
using System.Text.Json;

namespace GamePilot.Core.Activity;

public sealed record Driver(string Id, string Name, string Goal);
public sealed record Drive(string Key, string Game, string GameName, string Route, string? Context, long Started,
    string Stamp, string? Confirmed, string? Suggestion, bool Complete, DrivingMetrics Stats);
public sealed class DriverBook
{
    public const string Unknown = "?";
    public int Schema { get; init; } = 1;
    public List<Driver> Drivers { get; init; } = [new("a", "进阶", "出弯油门与转向协调"), new("b", "练习", "主动制动与平稳减速")];
    public Dictionary<string, Drive> Runs { get; init; } = [];
    public Dictionary<string, string> Overrides { get; init; } = [];
    public string Owner(Drive run) => Overrides.GetValueOrDefault(run.Key) ?? run.Confirmed ?? Unknown;
    public IEnumerable<Drive> History(string? driver, string? game) => Runs.Values
        .Where(r => (driver == null || Owner(r) == driver) && (game == null || r.Game == game)).OrderByDescending(r => r.Started);
    public IEnumerable<Drive> Baseline(Drive run)
    {
        if (Owner(run) == Unknown || string.IsNullOrWhiteSpace(run.Context) || !run.Complete || run.Stats.Coverage is not >= .95 || run.Route == "未知赛段") return [];
        return History(Owner(run), run.Game).Where(x => x.Complete && x.Route == run.Route && x.Context == run.Context &&
            x.Started < run.Started && x.Stats.Coverage >= .95);
    }
    public void Assign(string key, string? driver)
    {
        if (!Runs.ContainsKey(key)) throw new ArgumentException("未知跑次");
        if (driver == null) { Overrides.Remove(key); return; }
        if (driver != Unknown && !Drivers.Any(d => d.Id == driver)) throw new ArgumentException("未知玩家");
        Overrides[key] = driver;
    }
    public void Edit(string? id, string name, string goal)
    {
        name = name.Trim(); goal = goal.Trim();
        if (name is "待确认" or "全部玩家" || name.Length is < 1 or > 24 || goal.Length > 60 || Drivers.Any(d => d.Id != id && d.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("请填写不重复的昵称，最多 24 个字符，目标最多 60 个字符。");
        if (id == null) Drivers.Add(new(Guid.NewGuid().ToString("N"), name, goal));
        else Drivers[Drivers.FindIndex(d => d.Id == id)] = new(id, name, goal);
    }
    public static DriverBook Load(string file)
    {
        if (!File.Exists(file)) return new();
        return Validate(JsonSerializer.Deserialize<DriverBook>(File.ReadAllBytes(file)));
    }
    public static DriverBook Validate(DriverBook? b)
    {
        if (b == null) throw new InvalidDataException();
        if (b.Schema != 1 || b.Drivers == null || b.Runs == null || b.Overrides == null ||
            b.Drivers.Any(d => d == null || string.IsNullOrWhiteSpace(d.Name) || string.IsNullOrWhiteSpace(d.Id) || d.Id == Unknown) ||
            b.Drivers.Select(x => x.Id).Distinct().Count() != b.Drivers.Count ||
            b.Runs.Any(x => x.Value?.Stats == null || x.Key != x.Value.Key || x.Value.Started is < 0 or > 253402300799999))
            throw new InvalidDataException("档案格式不兼容。");
        return b;
    }
    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, this);
            stream.Flush(true);
        }
        if (File.Exists(file)) File.Replace(tmp, file, file + ".bak");
        else File.Move(tmp, file);
    }
}
