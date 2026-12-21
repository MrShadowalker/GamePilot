using GamePilot.Core.Marketplace;

namespace GamePilot;
partial class Shell
{
    readonly OfflineMarket offlineMarket=new(Path.Combine(local,"extensions","market"));
    readonly IEntitlementProvider marketAccess=new OfflineEntitlements();
    List<MarketRelease> marketReleases=[];
    List<string> marketIssues=[];
    bool marketLoaded,marketScanning;
    string marketStamp="";

    void OpenMarketFolder()
    {
        if(preview||closing)return;
        try
        {
            Directory.CreateDirectory(offlineMarket.Folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(offlineMarket.Folder){UseShellExecute=true});
        }
        catch(Exception e){Error("无法打开本机包目录",e);}
    }

    void ImportMarket()
    {
        if(preview||marketScanning||closing||installing)return;
        var picker=new Microsoft.Win32.OpenFileDialog{
            Title="导入到本机市场 · 仅复制并验证",Filter="GamePilot 插件包|*.gppkg",Multiselect=true};
        if(picker.ShowDialog(this)!=true)return;
        if(picker.FileNames.Length>16){notice.Text="一次最多导入 16 个包";return;}
        RefreshMarket(picker.FileNames);
    }

    async void RefreshMarket(string[] files)
    {
        if(preview||marketScanning||closing)return;
        marketLoaded=marketScanning=true;
        var ct=token.Token;
        var errors=new List<string>();
        marketReleases=[];
        marketStamp="";
        try
        {
            await Task.Yield();
            if(!closing && page=="插件市场")Render();
            foreach(var file in files)
            {
                ct.ThrowIfCancellationRequested();
                try{await offlineMarket.ImportAsync(file,ct);}
                catch(Exception e) when(e is not OperationCanceledException)
                {errors.Add(Path.GetFileName(file)+" · "+e.Message);}
            }
            var scan=await offlineMarket.ScanAsync(ct);
            errors.AddRange(scan.Issues);
            marketReleases=scan.Releases.ToList();
            marketStamp=DateTime.Now.ToString("HH:mm:ss")+"   ·   ";
            if(packages?.HistoryReader() is {} history)
                marketReleases.AddRange(await Task.Run(()=>history().Select(p=>MarketRelease.From(p,ReleaseSource.Previous)).ToList(),ct));
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(Exception e){errors.Add("目录检查未完成 · "+e.Message);}
        finally
        {
            marketIssues=errors;
            marketScanning=false;
            if(!closing && page=="插件市场")Render();
        }
    }
}
