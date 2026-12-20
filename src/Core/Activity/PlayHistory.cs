using System.Text.Json;
using GamePilot.Sdk;
namespace GamePilot.Core;
public sealed record Play(string Id, string Name, DateOnly Day, Guid Session, long Seconds);
public sealed class PlayHistory
{
    readonly Dictionary<string, (Game game, Guid session, DateTimeOffset since)> live = [];
    readonly List<Play> rows = [];
    LocalStore? store;
    readonly HashSet<int> changes = [];
    public static PlayHistory Open(LocalStore source)
    {
        var result = new PlayHistory { store = source };
        result.rows.AddRange(source.Read().Plays);
        return result;
    }
    string? file; bool dirty; DateTimeOffset saved;
    public IReadOnlyList<Play> Rows => rows;
    public static PlayHistory Open(string path)
    {
        var db = new PlayHistory { file = path };
        if (File.Exists(path))
        {
            var records = JsonSerializer.Deserialize<List<Play>>(File.ReadAllText(path)) ?? throw new InvalidDataException();
            if (records.Any(x => x == null || x.Seconds < 0 || x.Seconds > 90000 || string.IsNullOrEmpty(x.Id) || x.Name == null)) throw new InvalidDataException();
            db.rows.AddRange(records);
        }
        return db;
    }
    public void Update(IEnumerable<Game> games, DateTimeOffset now)
    {
        var active = games.Where(g => g.Running).ToDictionary(g => g.Id);
        bool ended = live.Keys.Any(id => !active.ContainsKey(id));
        foreach (var (id, entry) in live.ToArray())
        {
            var (game, session, since) = entry;
            var elapsed = (long)(now - since).TotalSeconds;
            if (elapsed < 0 || elapsed > 15) { live.Remove(id); continue; }
            while (elapsed > 0)
            {
                var day = DateOnly.FromDateTime(since.LocalDateTime);
                var midnight = new DateTimeOffset(since.LocalDateTime.Date.AddDays(1));
                var chunk = Math.Min(elapsed, Math.Max(1, (long)Math.Ceiling((midnight - since).TotalSeconds)));
                var i = rows.FindLastIndex(r => r.Session == session && r.Day == day);
                if (i < 0) rows.Add(new(id, game.Name, day, session, chunk));
                else rows[i] = rows[i] with { Seconds = rows[i].Seconds + chunk };
                if (store != null) changes.Add(i < 0 ? rows.Count - 1 : i);
                elapsed -= chunk; since = since.AddSeconds(chunk); dirty = true;
            }
            if (active.ContainsKey(id)) live[id] = (game, session, since); else live.Remove(id);
        }
        foreach (var g in active.Values) live.TryAdd(g.Id, (g, Guid.NewGuid(), now));
        if (ended || live.Count == 0 || now - saved >= TimeSpan.FromSeconds(30) || now < saved) { Flush(); saved = now; }
    }
    public void Flush()
    {
        if (!dirty) return;
        if (store != null)
        {
            store.Upsert(changes.Select(i => rows[i]));
            changes.Clear(); dirty = false; return;
        }
        if (file == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(rows));
        File.Move(file + ".tmp", file, true); dirty = false;
    }
    public static string Duration(long t) => t < 60 ? $"{t} 秒" : t < 3600 ? $"{t / 60} 分 {t % 60} 秒" : $"{t / 3600} 小时 {t / 60 % 60} 分";
}
