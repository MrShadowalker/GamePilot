using GamePilot.Core;
using GamePilot.Sdk;

static class CatalogChecks
{
    public static void Run(string dir, Action<bool, string> check)
    {
        Game[] games = [new("a", "Zulu Rally", "", 10, 120, true), new("b", "Alpha Rally", "", 50, 30), new("c", "Demo", "", 0, 0, true, true)];
        var q = new CatalogQuery();
        string Ids(string text = "") => string.Concat(q.Apply(games, ["a", "c"], new() { { "a", 5 }, { "b", 9 }, { "c", 12 } }, text).Select(g => g.Id));
        check(Ids() == "abc", "recent first");
        q.Reverse = true; check(Ids() == "bac", "unknown date stays last");
        q.Sort = GameSort.Size; check(Ids() == "abc", "unknown size stays last");
        q.Sort = GameSort.Name; q.Reverse = false; check(Ids() == "bca", "alphabetic order");
        q.Sort = GameSort.Hours; check(Ids() == "cba", "recorded hours descending");
        q.Source = GameSource.Steam; q.Running = true; q.Favorites = true;
        check(Ids("rALLy   ZU") == "a" && Ids("alpha") == "", "combined text source state and favorites");
        var path = Path.Combine(dir, "catalog.json"); new Preferences { Catalog = q, Glitch = true, ReduceMotion = true }.Save(path);
        check(Preferences.Load(path) is { Glitch:true, ReduceMotion:true }, "theme and motion preferences persist");
        check(new Preferences() is { Glitch:false, ReduceMotion:false }, "default appearance");
        q = Preferences.Load(path).Catalog; check(Ids() == "a" && q.Sort == GameSort.Hours, "saved catalog preferences");
        q.ClearFilters(GameSource.Local); check(Ids() == "c", "local only");
        q.ClearFilters(); check(Ids() == "cba", "reset retains sort");
    }
}
