using GamePilot.Sdk;
namespace GamePilot.Core;

public enum GameSort { Recent, Hours, Name, Size }
public enum GameSource { All, Steam, Local }

public sealed class CatalogQuery
{
    public GameSort Sort { get; set; }
    public GameSource Source { get; set; }
    public bool Reverse { get; set; }
    public bool Favorites { get; set; }
    public bool Running { get; set; }
    public bool Ascending => (Sort == GameSort.Name) != Reverse;

    public void ClearFilters(GameSource source = GameSource.All)
    {
        Source = source;
        Favorites = Running = false;
    }

    public IEnumerable<Game> Apply(IEnumerable<Game> games, HashSet<string> stars, Dictionary<string, long> seconds, string search)
    {
        var terms = search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var filtered = games.Where(g =>
            (!Favorites || stars.Contains(g.Id)) && (!Running || g.Running) &&
            (Source == GameSource.All || g.Local == (Source == GameSource.Local)) &&
            terms.All(t => g.Name.Contains(t, StringComparison.OrdinalIgnoreCase)));
        var names = StringComparer.CurrentCultureIgnoreCase;
        long Value(Game g) => Sort switch
        {
            GameSort.Hours => seconds.GetValueOrDefault(g.Id),
            GameSort.Size => g.Bytes,
            _ => g.LastPlayed
        };
        IOrderedEnumerable<Game> ordered;
        if (Sort == GameSort.Name)
            ordered = Ascending ? filtered.OrderBy(g => g.Name, names) : filtered.OrderByDescending(g => g.Name, names);
        else
        {
            var known = filtered.OrderBy(g => Sort == GameSort.Hours ? !seconds.ContainsKey(g.Id) : Value(g) <= 0);
            ordered = (Ascending ? known.ThenBy(Value) : known.ThenByDescending(Value)).ThenBy(g => g.Name, names);
        }
        return ordered.ThenBy(g => g.Id, StringComparer.Ordinal);
    }
}
