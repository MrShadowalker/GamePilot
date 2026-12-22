using GamePilot.Core.Marketplace;

namespace GamePilot;
partial class Shell
{
    readonly List<Plugin> catalog;
    int marketFilter;
    void Register(Plugin p)
    {
        if (busy || installing) { notice.Text = "正在刷新，请稍后重试"; return; }
        if (plugins.Contains(p))
        {
            try{PluginDependencies.Validate(plugins.Where(x=>x!=p).ToList());}
            catch(InvalidDataException e){notice.Text=e.Message;return;}
        }
        if (plugins.Contains(p)) { sessions.Players.Revoke(p.Info.Id); plugins.Remove(p); prefs.Installed.Remove(p.Info.Id); }
        else if (!plugins.Any(x => x.Info.Id == p.Info.Id)) { plugins.Add(p); prefs.Installed.Add(p.Info.Id); prefs.Disabled.Remove(p.Info.Id); }
        Save(); SyncLive(); Render();
    }
    string? marketDetail,marketPublisher;
    readonly Stack<(string? Detail,string? Publisher)> marketTrail=new();
    void ResetMarket()
    {
        onlinePage=false;
        marketTrail.Clear();
        marketDetail=marketPublisher=null;
    }
    void Browse(string? detail=null,string? author=null)
    {
        if(detail==null && author==null)
            (marketDetail,marketPublisher)=marketTrail.TryPop(out var last)?last:default;
        else
        {
            marketTrail.Push((marketDetail,marketPublisher));
            (marketDetail,marketPublisher)=(detail,author);
        }
        screen.ScrollToTop();
        Render();
    }

    void Market()
    {
        if(onlinePage){OnlinePage();return;}
        if(!preview&&!marketLoaded&&!marketScanning)RefreshMarket([]);
        var all=MarketCatalog.Build(plugins,catalog,marketReleases,id=>packages?.Managed(id)==true,reviews);
        all=all.Select(x=>x.Candidate is {} candidate && x.Blocked==null && reviews?.Status(candidate).Allowed!=true
            ?x with{Blocked=ReviewLabel(candidate)}:x).ToList();
        if(marketPublisher!=null){DeveloperPage(all,marketPublisher);return;}
        if(marketDetail!=null)
        {
            if(all.FirstOrDefault(x=>x.Key==marketDetail) is {} item)ProductPage(item);
            else body.Children.Add(Text("目录已变更，请返回市场重新选择。",14,sub));
            return;
        }
        var tools=Row();
        tools.Children.Add(Small("\uE8B7","打开本机包目录",OpenMarketFolder));
        Append(tools,ActionBtn("在线目录",()=>{if(marketScanning){notice.Text="本机目录检查中，请稍后再打开";return;}onlinePage=true;screen.ScrollToTop();LoadOnline();}));
        Append(tools,ActionBtn("导入包",ImportMarket));
        Append(tools,ActionBtn(marketScanning?"检查中…":"检查更新",()=>RefreshMarket([]),true));
        var status=new StackPanel();
        status.Children.Add(Text($"本机目录   /   {all.Count} 款     ·     {all.Count(x=>x.Update)} 项可更新",15,fg,true));
        status.Children.Add(Text(marketScanning?"正在验证本机安装包…":marketStamp+"仅检查本机包，导入后不会自动安装",12,sub));
        body.Children.Add(Box(Pair(status,tools),card,12,15));
        foreach(var issue in marketIssues.Take(4)) body.Children.Add(MarketText(issue));
        if(marketIssues.Count>4)body.Children.Add(Text($"另有 {marketIssues.Count-4} 项未通过检查",12,sub));
        body.Children.Add(Gap(14));
        body.Children.Add(Choice(["全部","可安装","已安装","可更新","收藏","待处理"],marketFilter,i=>marketFilter=i));
        body.Children.Add(Gap(14));
        var items=all.Where(x=>PluginMatches(x.Latest.Info)&&(marketFilter switch{
            1=>x.CanInstall,2=>x.Installed!=null,3=>x.Update,4=>prefs.PluginShelf.Favorites.Contains(x.Key),5=>x.Blocked!=null||x.History.Any(r=>!r.Proof.Bundled && reviews?.Status(r).Allowed!=true),_=>true
        })).ToList();
        foreach(var item in items)MarketCard(item);
        if(items.Count==0)body.Children.Add(Text(marketFilter==3?"当前筛选下没有可用的本地更新。":"暂无匹配插件，可重置筛选或导入 .gppkg。",14,sub));
    }

    static string Availability(MarketListing item)=>item.Blocked!=null?"需处理":
        item.Update?"可更新":item.Installed!=null?"已安装":item.CanInstall?"可安装":"仅历史";
    void MarketCard(MarketListing item)
    {
        var m=item.Latest.Info;
        var block=new StackPanel();
        var tools=Row();
        tools.Children.Add(Favorite(item.Key));
        Append(tools,ActionBtn(item.Update?"查看更新":"详情",()=>Browse(item.Key),item.Update));
        var title=new StackPanel();
        title.Children.Add(Text(m.Name,17,fg,true));
        var rating=prefs.PluginShelf.Ratings.GetValueOrDefault(item.Key);
        title.Children.Add(Text($"{Availability(item)}    /    v{m.PluginVersion}    ·    {(rating==0?"未评分":$"我的评分 {rating} / 5")}",12,item.Update||item.CanInstall?lime:sub));
        block.Children.Add(Pair(title,tools));
        block.Children.Add(Gap(9));
        block.Children.Add(Text(item.Blocked??m.Description,13,sub));
        block.Children.Add(Gap(10));
        var author=Button(Text(m.Publisher!,13,fg),()=>Browse(author:item.Latest.Proof.Fingerprint),hover,12,30);
        author.MaxWidth=190;
        block.Children.Add(Pair(Text(Describe(m),12,sub),author));
        body.Children.Add(Box(block,card,14,17));
        body.Children.Add(Gap(12));
    }
}
