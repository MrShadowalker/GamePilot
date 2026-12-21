using GamePilot.Sdk;
using System.Text.RegularExpressions;
namespace GamePilot.Core;

public sealed class CapabilityPlan
{
    public List<Plugin> Ordered { get; } = [];
    public Dictionary<string, string> Blocked { get; } = [];
    public HashSet<string> Available { get; } = [Topics.Clock];

    public static bool Valid(Manifest m)
    {
        if (m.Api is not (1 or 2) || (m.Api == 2 && m.Scope != "session")) return false;
        if (!Players.PlayerAccess.Valid(m)) return false;
        if (m.GameIds?.Any(string.IsNullOrWhiteSpace) == true) return false;
        if (m.Api == 1 && (m.Requires?.Length > 0 || m.Optional?.Length > 0 || m.Provides?.Length > 0)) return false;
        var names = (m.Provides ?? []).Concat(m.Requires ?? []).Concat(m.Optional ?? []).ToArray();
        return names.Length <= 48 && names.All(ValidKey) && names.Distinct().Count() == names.Length
            && !(m.Provides ?? []).Any(x => x.StartsWith("core.", StringComparison.Ordinal))
            && (m.Domains ?? []).All(ValidKey);
    }
    static bool ValidKey(string? s) => s is { Length: > 0 and <= 80 } && Regex.IsMatch(s, @"\A[a-z][a-z0-9_-]*(?:\.[a-z][a-z0-9_-]*)*\z");

    public static CapabilityPlan Resolve(string game, IEnumerable<Plugin> enabled, Profile profile, Manifest? feed = null)
    {
        var plan = new CapabilityPlan();
        if (feed != null && Valid(feed) && feed.GameIds?.Contains(game) == true) plan.Available.UnionWith(feed.Provides ?? []);
        var candidates = enabled.Where(p => p.Info.Scope == "session" &&
            (p.Info.GameIds == null || p.Info.GameIds.Contains(game)) && !profile.Off.Contains(p.Info.Id)).ToList();
        foreach (var group in candidates.GroupBy(p => p.Info.Id).Where(x => x.Count() > 1)) plan.Blocked[group.Key] = "插件标识重复";
        foreach (var p in candidates.Where(p => !Valid(p.Info))) plan.Blocked[p.Info.Id] = "清单无效";
        candidates.RemoveAll(p => plan.Blocked.ContainsKey(p.Info.Id));
        foreach (var group in candidates.SelectMany(p => (p.Info.Provides ?? []).Select(topic => (topic, p))).GroupBy(x => x.topic).Where(group => group.Count() > 1 || plan.Available.Contains(group.Key)))
            foreach (var item in group) plan.Blocked[item.p.Info.Id] = "来源冲突 · " + group.Key;
        candidates.RemoveAll(p => plan.Blocked.ContainsKey(p.Info.Id));
        while (candidates.Count > 0)
        {
            var ready = candidates.FirstOrDefault(p => (p.Info.Requires ?? []).All(plan.Available.Contains));
            if (ready == null) break;
            candidates.Remove(ready);
            plan.Ordered.Add(ready);
            plan.Available.UnionWith(ready.Info.Provides ?? []);
        }
        var pending = candidates.SelectMany(p => p.Info.Provides ?? []).ToHashSet();
        while (candidates.Count > 0)
        {
            var missing = candidates.FirstOrDefault(p => (p.Info.Requires ?? []).Any(t => !plan.Available.Contains(t) && !pending.Contains(t)));
            if (missing == null) break;
            plan.Blocked[missing.Info.Id] = "缺少能力 · " + string.Join(", ", (missing.Info.Requires ?? []).Except(plan.Available).Except(pending));
            pending.ExceptWith(missing.Info.Provides ?? []);
            candidates.Remove(missing);
        }
        foreach (var p in candidates) plan.Blocked[p.Info.Id] = "循环依赖或依赖环路 · " + string.Join(", ", (p.Info.Requires ?? []).Except(plan.Available));
        return plan;
    }
}
