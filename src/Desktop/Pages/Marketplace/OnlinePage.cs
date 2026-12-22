using GamePilot.Core.Marketplace;
namespace GamePilot;
partial class Shell
{
    bool onlinePage,downloading,syncingTrust;
    string trustStatus="";
    readonly System.Windows.Threading.DispatcherTimer catalogTimer=new(){Interval=TimeSpan.FromMinutes(10)};
    void StartCatalogSync()
    {
        if(preview||reviews==null||string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GP_CATALOG_PIN")))return;
        catalogTimer.Tick+=(_,_)=>SyncCatalog();
        catalogTimer.Start();
        SyncCatalog();
    }

    async void SyncCatalog()
    {
        if(closing||syncingTrust||downloading||reviews==null)return;
        syncingTrust=true;
        try
        {
            using var client=new DistributionClient(DesktopAccount.Origin,reviews);
            var entries=await client.ListAsync(token.Token);
            if(!closing)
            {
                remoteItems=entries;
                trustStatus=$"吊销同步完成   {DateTime.Now:HH:mm:ss}";
                ApplyCatalogPolicy();
                if(page=="插件市场")Render();
            }
        }
        catch(Exception){if(!closing)trustStatus="同步失败，保留本机已知吊销记录";}
        finally{syncingTrust=false;}
    }
    void ApplyCatalogPolicy()
    {
        if(plugins.Any(p=>!Allowed(p)&&(!prefs.Disabled.Contains(p.Info.Id)||p.Approved(prefs))))
            EnforceRevocations();
    }
    CatalogItem[] remoteItems=[];
    string distributionMessage="";

    async void LoadOnline(CatalogItem? item=null)
    {
        if(preview||closing)return;
        if(downloading){Render();return;}
        downloading=true;
        distributionMessage=item==null?"正在读取本机服务目录…":"正在下载并核对签名…";
        if(item==null)remoteItems=[];
        Render();
        try
        {
            using var client=new DistributionClient(DesktopAccount.Origin,reviews??throw new InvalidDataException("审核库不可用"));
            if(item==null)
            {
                remoteItems=await client.ListAsync(token.Token);
                trustStatus=$"吊销同步完成   {DateTime.Now:HH:mm:ss}";
                distributionMessage=$"{remoteItems.Length} 个已上架版本   ·   下载后仍需本机审核和授权";
            }
            else
            {
                var release=await client.FetchAsync(item,offlineMarket,token.Token);
                marketReleases.RemoveAll(r=>r.Proof==release.Proof);
                marketReleases.Add(release);
                if(page=="插件市场"&&onlinePage)
                {
                    ResetMarket();
                    marketDetail=release.Key;
                    screen.ScrollToTop();
                }
                notice.Text="已验签并加入本机目录，未自动安装";
            }
        }
        catch(OperationCanceledException){distributionMessage="请求取消或超时，请重试。";}
        catch(InvalidDataException e){distributionMessage="包未导入 · "+e.Message;}
        catch(Exception){distributionMessage="目录或安装包不可用，请确认本地 HTTPS 服务和证书，刷新后重试。";}
        finally{downloading=false;if(!closing){ApplyCatalogPolicy();if(page=="插件市场")Render();}}
    }

    void OnlinePage()
    {
        body.Children.Add(Pair(Text("在线目录   /   本机 HTTPS",18,fg,true),ActionBtn("刷新目录",()=>LoadOnline())));
        body.Children.Add(MarketText(distributionMessage));
        if(trustStatus.Length>0)body.Children.Add(Text(trustStatus,13,sub));
        foreach(var item in remoteItems)
        {
            var m=item.Info;
            var current=plugins.FirstOrDefault(p=>p.Info.Id==m.Id&&p.Proof?.Fingerprint==item.Fingerprint);
            bool newer=current!=null&&Version.Parse(m.PluginVersion)>Version.Parse(current.Info.PluginVersion!);
            var block=new StackPanel();
            var action=ActionBtn(newer?"下载更新":"下载到本机",()=>LoadOnline(item),newer);
            action.IsEnabled=!downloading&&!marketScanning;
            block.Children.Add(Pair(Text(m.Name+"   v"+m.PluginVersion,16,fg,true),action));
            block.Children.Add(MarketText($"{m.Publisher}   ·   {m.Id}   ·   {item.Size/1024d:N1} KiB"+
                (current==null?"":"   ·   已安装 v"+current.Info.PluginVersion)));
            block.Children.Add(MarketText(m.Description));
            block.Children.Add(MarketText("公钥 SHA-256   "+item.Fingerprint));
            body.Children.Add(Gap(12));
            body.Children.Add(Box(block,card,14,16));
        }
    }
}
