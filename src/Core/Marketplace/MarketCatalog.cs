namespace GamePilot.Core.Marketplace;

public sealed record MarketListing(MarketRelease Latest,IReadOnlyList<MarketRelease> History,
    Plugin? Installed,Plugin? Bundled,MarketRelease? Candidate,string? Blocked)
{
    public string Key=>Latest.Key;
    public bool Update=>Installed!=null && Candidate!=null && Blocked==null;
    public bool CanInstall=>Installed==null && Blocked==null && (Bundled!=null||Candidate!=null);
}

public static class MarketCatalog
{
    public static List<MarketListing> Build(IReadOnlyCollection<Plugin> installed,IReadOnlyCollection<Plugin> optional,
        IEnumerable<MarketRelease> releases,Func<string,bool> managed,ReviewBoard? policy=null)
    {
        var result=new List<MarketListing>();
        var all=installed.Select(p=>MarketRelease.From(p,ReleaseSource.Installed))
            .Concat(optional.Select(p=>MarketRelease.From(p,ReleaseSource.Bundled))).Concat(releases);
        foreach(var group in all.GroupBy(r=>r.Key,StringComparer.Ordinal))
        {
            var history=group.OrderByDescending(r=>r.Number).ThenBy(r=>r.Source)
                .DistinctBy(r=>r.Proof.Digest).ToList();
            var latest=history[0];
            bool Matches(Plugin p)=>p.Info.Id==latest.Info.Id && (p.Proof!.Fingerprint==latest.Proof.Fingerprint||policy?.Successor(p.Proof.Fingerprint,latest)==true);
            var current=installed.FirstOrDefault(Matches);
            var bundled=optional.FirstOrDefault(Matches);
            var archive=history.FirstOrDefault(r=>r.Source==ReleaseSource.Archive);
            if(current!=null && archive?.Number<=Version.Parse(current.Info.PluginVersion!))archive=null;
            string? blocked=null;
            if(current==null && installed.Any(p=>p.Info.Id.Equals(latest.Info.Id,StringComparison.OrdinalIgnoreCase)))
                blocked="同名插件来自其他发布者或标识大小写冲突";
            else if(history.GroupBy(r=>r.Number).Any(g=>g.Count()>1))
                blocked="同一版本存在多个内容不同的包，请核对来源";
            else if(archive!=null)
            {
                if(current!=null && !managed(current.Info.Id))blocked="手动安装版本，请先迁出原目录";
                else
                {
                    var next=installed.Where(p=>p!=current).Append(new Plugin(archive.Info,""){Proof=archive.Proof}).ToList();
                    try{PluginDependencies.Validate(next);}
                    catch(InvalidDataException ex){blocked=ex.Message;}
                }
            }
            result.Add(new(latest,history,current,bundled,archive,blocked));
        }
        return result.OrderByDescending(x=>x.Update).ThenByDescending(x=>x.CanInstall)
            .ThenBy(x=>x.Latest.Info.Name,StringComparer.CurrentCulture).ToList();
    }
}
