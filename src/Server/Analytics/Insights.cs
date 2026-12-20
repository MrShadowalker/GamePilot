using GamePilot.Core.Analytics;
namespace GamePilot.Server;

internal static class Insights
{
    static bool Automatic(UsageItem i)=>i.Key is "capture.ready" or "hud.visible";
    public static object Read(IReadOnlyList<UsageUpload> rows,DateOnly today,int days,string? version)
    {
        var filtered=rows.Where(x=>version==null || x.Version==version).ToArray();
        var active=filtered.Where(x=>x.Snapshot.Items.Any(i=>i.Succeeded)).ToArray();
        object Totals(IEnumerable<UsageUpload> source)
        {
            var users=source.GroupBy(x=>x.Installation).ToArray();
            int With(Func<UsageItem,bool> match)=>users.Count(u=>u.Any(x=>x.Snapshot.Items.Any(i=>i.Succeeded && match(i))));
            return new {
                active=users.Length, manual=With(i=>!Automatic(i)), automatic=With(Automatic),
                repeat=users.Count(u=>u.Count()>1)
            };
        }
        var byDay=active.ToLookup(x=>x.Snapshot.Day);
        var trend=Enumerable.Range(1-days,days).Select(offset=>{
            var day=today.AddDays(offset);
            return new {day,totals=Totals(byDay[day])};
        }).ToArray();
        var activeIds=active.Select(x=>x.Installation).ToHashSet();
        var features=UsageKeys.All.Select(key=>{
            var groups=filtered.SelectMany(x=>x.Snapshot.Items.Where(i=>i.Key==key)
                .Select(item=>(x.Installation,item))).GroupBy(x=>x.Installation).ToArray();
            return new {
                key,eligible=groups.Count(g=>activeIds.Contains(g.Key)),
                attempted=groups.Count(g=>g.Any(x=>x.item.Attempted)),
                succeeded=groups.Count(g=>g.Any(x=>x.item.Succeeded)),
                repeated=groups.Count(g=>g.Count(x=>x.item.Succeeded)>1),
                failed=groups.Count(g=>g.Any(x=>x.item.Failures!=Failure.None))
            };
        }).ToArray();
        return new { today, days, versions=rows.Select(x=>x.Version).Distinct().OrderByDescending(Version.Parse).ToArray(),
            snapshots=filtered.Length, totals=Totals(active), trend, features };
    }
}
