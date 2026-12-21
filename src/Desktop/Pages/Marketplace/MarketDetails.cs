using GamePilot.Core.Marketplace;

namespace GamePilot;
partial class Shell
{
    static TextBlock MarketText(string value)
    {
        var text=Text(value,14,sub);
        text.TextWrapping=TextWrapping.Wrap;
        text.LineHeight=23;
        return text;
    }

    Button Favorite(string key)
    {
        bool saved=prefs.PluginShelf.Favorites.Contains(key);
        return Small(saved?"\uE735":"\uE734",saved?"取消收藏":"收藏",()=>{
            prefs.PluginShelf.Toggle(key);Save();Render();
        },saved);
    }

    void ProductPage(MarketListing item)
    {
        var release=item.Candidate??item.Latest;
        var m=release.Info;
        var block=new StackPanel();
        var tools=Row();
        tools.Children.Add(Favorite(item.Key));
        if(item.Installed!=null)
            Append(tools,ActionBtn("管理",()=>{domain=null;pluginSearch=m.Id;pluginStatus=0;Go("插件中心");}));
        if(item.Bundled is {} optional && item.Blocked==null)
            Append(tools,ActionBtn(item.Installed==null?"安装":"卸载",()=>Register(optional),item.Installed==null));
        else if(item.Blocked==null && item.Candidate is {} offer && reviews?.Status(offer).Allowed==true)
            Append(tools,ActionBtn(item.Update?"查看升级计划":"查看安装计划",()=>InstallSelection([],offer),true));
        block.Children.Add(Pair(Text(m.Name,21,fg,true),tools));
        block.Children.Add(Gap(6));
        block.Children.Add(Text($"{Availability(item)}    /    {(item.Update?"v"+item.Installed!.Info.PluginVersion+" → ":"")}v{m.PluginVersion}    ·    {m.Id}",13,lime));
        block.Children.Add(Gap(12));
        block.Children.Add(MarketText(m.Description));
        block.Children.Add(Gap(12));
        block.Children.Add(Pair(Text(m.Publisher!+(release.Proof.Bundled?"   ·   内置":"   ·   发布者自述"),14,fg,true),
            ActionBtn("开发者主页",()=>Browse(author:release.Proof.Fingerprint))));
        if(!release.Proof.Bundled)block.Children.Add(MarketText(ReviewLabel(release)+"   ·   在下方版本历史中操作   ·   Windows AppContainer"));
        if(item.Blocked!=null && item.Blocked!=ReviewLabel(release))block.Children.Add(CompareText("暂不可安装 · "+item.Blocked));
        body.Children.Add(Box(block,card,14,19));
        body.Children.Add(Gap(12));
        var stars=Row();
        var rating=prefs.PluginShelf.Ratings.GetValueOrDefault(item.Key);
        void Rate(int score){prefs.PluginShelf.Rate(item.Key,score);Save();Render();}
        foreach(int score in Enumerable.Range(1,5))
            Append(stars,Small(score<=rating?"\uE735":"\uE734",score+" 分",()=>Rate(score),score<=rating),4);
        if(rating>0)Append(stars,ActionBtn("清除",()=>Rate(0)));
        var caption=new StackPanel();
        caption.Children.Add(Text(rating==0?"为插件评分":$"我的评分   {rating} / 5",15,fg,true));
        caption.Children.Add(Text("仅本机保存   ·   社区评分尚未接入",12,sub));
        body.Children.Add(Box(Pair(caption,stars),card,14,16));
        body.Children.Add(Gap(12));
        var spec=new StackPanel();
        spec.Children.Add(Text("兼容性与权限",16,fg,true));
        spec.Children.Add(Gap(8));
        spec.Children.Add(MarketText($"GamePilot ≥ {m.MinHost} 且 < {m.MaxHostExclusive}    /    API {m.Api}"));
        spec.Children.Add(MarketText("权限 · "+PermissionText(m)));
        spec.Children.Add(MarketText("依赖 · "+(m.Dependencies is {Length:>0} deps?
            string.Join("、",deps.Select(d=>$"{d.Id} ≥ {d.MinVersion} 且 < {d.MaxVersionExclusive}")):"无插件依赖")));
        body.Children.Add(Box(spec,card,14,16));
        body.Children.Add(Gap(18));
        body.Children.Add(Text($"版本历史    /    本机可见 {item.History.Count} 项",16,fg,true));
        foreach(var row in item.History)
        {
            var source=row.Source switch{
                ReleaseSource.Installed=>"已安装",ReleaseSource.Previous=>"回滚备份",
                ReleaseSource.Bundled=>"随应用提供",_=>"本机包"
            };
            var history=new StackPanel();
            history.Children.Add(Pair(Text("v"+row.Info.PluginVersion,15,fg,true),Text(source+"   "+row.Info.ReleaseDate,13,sub)));
            history.Children.Add(Gap(6));
            history.Children.Add(MarketText(row.Info.ReleaseNotes??"发布者未提供本版说明。"));
            ReviewControls(history,row);
            body.Children.Add(Gap(10));
            body.Children.Add(Box(history,card,12,16));
        }
    }

    void DeveloperPage(List<MarketListing> all,string fingerprint)
    {
        var items=all.Where(x=>x.Latest.Proof.Fingerprint==fingerprint).ToList();
        if(items.Count==0){body.Children.Add(Text("本机目录已变更，请返回。",14,sub));return;}
        var info=new StackPanel();
        var names=items.Select(x=>x.Latest.Info.Publisher).Distinct();
        info.Children.Add(Text("开发者主页    /    "+items.Count+" 款插件",13,lime));
        info.Children.Add(Gap(8));
        info.Children.Add(Text(string.Join(" · ",names),21,fg,true));
        info.Children.Add(Gap(8));
        if(items[0].Latest.Proof.Bundled)
            info.Children.Add(MarketText("随 GamePilot 提供的内置插件，由应用内置清单校验。"));
        else
        {
            info.Children.Add(MarketText("按签名公钥归组。名称与简介由发布者填写，真实身份未经认证。"));
            info.Children.Add(MarketText("SHA-256   "+fingerprint));
            if(reviews!=null)
            {
                info.Children.Add(Gap(12));
                info.Children.Add(Text("本机审核记录 · 最近 12 项",15,fg,true));
                foreach(var record in reviews.History(fingerprint).Take(12))
                    info.Children.Add(MarketText($"{record.At.LocalDateTime:g}   {record.Id} v{record.Version}   {DecisionName(record.Action)} · {record.Reason}"));
            }
            foreach(var bio in items.Select(x=>x.Latest.Info.PublisherBio).OfType<string>().Distinct())
                info.Children.Add(MarketText(bio));
        }
        body.Children.Add(Box(info,card,14,20));
        body.Children.Add(Gap(16));
        foreach(var item in items)MarketCard(item);
    }
}
