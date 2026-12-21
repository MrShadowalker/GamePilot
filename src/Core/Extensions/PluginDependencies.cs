using GamePilot.Sdk;

namespace GamePilot.Core;

public static class PluginDependencies
{
    public static string? Problem(Plugin plugin,IReadOnlyCollection<Plugin> installed,Preferences? enabled=null)
    {
        if(plugin.Info.Dependencies is not {Length:>0})return null;
        var seen=new HashSet<string>();
        var pending=new HashSet<string>();
        string? Check(Plugin item)
        {
            if(seen.Contains(item.Info.Id))return null;
            if(!pending.Add(item.Info.Id))return "循环依赖 · "+item.Info.Id;
            foreach(var dep in item.Info.Dependencies??[])
            {
                var found=installed.FirstOrDefault(p=>p.Info.Id==dep.Id);
                var range=$"{dep.Id} ≥ {dep.MinVersion} 且 < {dep.MaxVersionExclusive}";
                if(found==null)return "缺少依赖 · "+range;
                if(!string.Equals(found.Proof?.Fingerprint,dep.PublisherKey,StringComparison.OrdinalIgnoreCase))
                    return "依赖发布者不符 · "+dep.Id;
                var version=Version.Parse(found.Info.PluginVersion!);
                if(version<Version.Parse(dep.MinVersion)||version>=Version.Parse(dep.MaxVersionExclusive))
                    return $"依赖版本不符 · {range}，当前 {version}";
                if(enabled!=null && (enabled.Disabled.Contains(dep.Id)||!found.Approved(enabled)))
                    return "请先启用 · "+dep.Id;
                if(Check(found) is {} reason)return reason;
            }
            pending.Remove(item.Info.Id);
            seen.Add(item.Info.Id);
            return null;
        }
        return Check(plugin);
    }

    public static void Validate(IReadOnlyCollection<Plugin> all)
    {
        if(all.GroupBy(p=>p.Info.Id,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))
            throw new InvalidDataException("插件标识重复，不能覆盖手工安装的插件");
        foreach(var p in all)
            if(Problem(p,all) is {} issue)throw new InvalidDataException(p.Info.Id+" · "+issue);
    }
}
