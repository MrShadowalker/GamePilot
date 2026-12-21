using System.Text.RegularExpressions;
using GamePilot.Sdk;

namespace GamePilot.Core;

public static class PluginPolicy
{
    public static readonly string[] Bundled=["Rally","Storage","Session","Calendar","Break"];
    public static bool Reserved(string id)=>Bundled.Contains(id,StringComparer.OrdinalIgnoreCase);
    public static string Folder(string id)=>id is "Calendar" or "Break"?"catalog":"plugins";

    public static string[] Required(Manifest m)
    {
        var scopes=new List<string>{m.Scope+".read"};
        if(m.PlayerOptions!=null)scopes.Add("player.preferences");
        if(m.Provides?.Length>0)scopes.Add("signals.publish");
        foreach(var key in (m.Requires??[]).Concat(m.Optional??[]))
            if(key!=Topics.Clock)scopes.Add("signal.read."+key);
        return scopes.Distinct().Order(StringComparer.Ordinal).ToArray();
    }

    static Version Number(string? value)
    {
        if(!Version.TryParse(value,out var number)||number.Build<0||number.Revision>=0||value!=number.ToString(3))
            throw new InvalidDataException("版本号必须为 x.y.z");
        return number;
    }

    public static void Validate(Manifest m,Version host)
    {
        if(m.Id==null || !Regex.IsMatch(m.Id,@"\A[A-Za-z][A-Za-z0-9_-]{0,47}\z") ||
            m.Scope is not ("session" or "report" or "library") || !CapabilityPlan.Valid(m))
            throw new InvalidDataException("不支持的标识、协议或能力声明");
        if(m.Name is not {Length:>0 and <=80} || m.Description is not {Length:<=512} ||
            m.Publisher is not {Length:>0 and <=64} || string.IsNullOrWhiteSpace(m.Publisher) ||
            (m.Name+m.Description+m.Publisher).Any(c=>char.IsControl(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))
            throw new InvalidDataException("请核对插件名称、说明与发布者");
        if(!Reserved(m.Id) && m.Publisher.Trim().Equals("GamePilot",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("GamePilot 为内置发布者保留名称");
        if(m.ReleaseNotes is {Length:>1200} || m.PublisherBio is {Length:>360} ||
            (m.ReleaseNotes+m.PublisherBio)?.Any(c=>char.IsControl(c) && c!='\n' && c!='\r' ||
                char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format)==true ||
            m.ReleaseDate!=null && !DateOnly.TryParseExact(m.ReleaseDate,"yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out _))
            throw new InvalidDataException("发行说明、日期或发布者简介无效");
        var deps=m.Dependencies??[];
        if(deps.Length>32 || deps.Any(d=>d==null || d.Id==null ||
            !Regex.IsMatch(d.Id,@"\A[A-Za-z][A-Za-z0-9_-]{0,47}\z") ||
            d.Id.Equals(m.Id,StringComparison.OrdinalIgnoreCase) ||
            Number(d.MinVersion)>=Number(d.MaxVersionExclusive) ||
            (Reserved(d.Id)?d.PublisherKey!="GamePilot":d.PublisherKey is not {Length:64} || !d.PublisherKey.All(char.IsAsciiHexDigit)))
            || deps.Select(d=>d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=deps.Length)
            throw new InvalidDataException("依赖标识、版本区间或发布者指纹无效");
        _=Number(m.PluginVersion);
        var min=Number(m.MinHost);
        var max=Number(m.MaxHostExclusive);
        if(host<min||host>=max)throw new InvalidDataException($"宿主 {host} 不在兼容范围 [{min}, {max})");
        var required=Required(m);
        if(m.Permissions==null||!m.Permissions.Order(StringComparer.Ordinal).SequenceEqual(required))
            throw new InvalidDataException("需要准确声明权限 "+string.Join(", ",required));
    }
}
