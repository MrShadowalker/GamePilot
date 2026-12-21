namespace GamePilot.Core.Marketplace;

public sealed class OfflineMarket(string root):IMarketSource,IPackageDistributor
{
    public string Folder {get;}=Path.GetFullPath(Path.Combine(root,"packages"));
    readonly string scratch=Path.GetFullPath(Path.Combine(root,"staging"));
    static MarketRelease Read(string file,string scratch)
    {
        using var stage=PluginArchive.Stage(file,scratch);
        return MarketRelease.From(stage.Plugin,ReleaseSource.Archive) with{Artifact=file};
    }

    public Task<MarketRelease> ImportAsync(string file,CancellationToken token)=>Task.Run(()=>
    {
        token.ThrowIfCancellationRequested();
        if(!file.EndsWith(".gppkg",StringComparison.OrdinalIgnoreCase)||new FileInfo(file).Length>257L*1024*1024)
            throw new InvalidDataException("仅接受有效大小的 .gppkg 文件");
        Directory.CreateDirectory(Folder);
        Directory.CreateDirectory(scratch);
        var copy=Path.Combine(scratch,Guid.NewGuid().ToString("N")+".gppkg");
        try
        {
            File.Copy(file,copy);
            var release=Read(copy,scratch);
            token.ThrowIfCancellationRequested();
            var path=Path.Combine(Folder,release.Proof.Fingerprint+"-"+release.Proof.Digest+".gppkg");
            if(!File.Exists(path)&&Directory.EnumerateFiles(Folder,"*.gppkg").Take(256).Count()>=256)
                throw new InvalidDataException("本机市场最多保存 256 个包");
            File.Move(copy,path,true);
            return release with{Artifact=path};
        }
        finally{if(File.Exists(copy))File.Delete(copy);}
    },token);

    public Task<MarketScan> ScanAsync(CancellationToken token)=>Task.Run(()=>
    {
        List<MarketRelease> releases=[];
        List<string> issues=[];
        if(Directory.Exists(Folder))
        {
            foreach(var path in Directory.EnumerateFiles(Folder,"*.gppkg").Order(StringComparer.Ordinal).Take(257))
            {
                token.ThrowIfCancellationRequested();
                if(releases.Count+issues.Count==256){issues.Add("本次仅检查前 256 个包");break;}
                try{releases.Add(Read(path,scratch));}
                catch(Exception e) when(e is not OperationCanceledException)
                {
                    issues.Add(Path.GetFileName(path)+" · "+(e is InvalidDataException?e.Message:"无法读取或验证签名"));
                }
            }
        }
        return new MarketScan(releases,issues);
    },token);

    public Task<StagedPlugin> StageAsync(MarketRelease release,string destination,CancellationToken token)=>Task.Run(()=>
    {
        token.ThrowIfCancellationRequested();
        if(release is not {Source:ReleaseSource.Archive,Artifact:{} path} ||
            !string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),Folder,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("未找到本地发行包");
        var staged=PluginArchive.Stage(path,destination);
        if(staged.Plugin.Proof!=release.Proof || token.IsCancellationRequested)
        {
            staged.Dispose();
            token.ThrowIfCancellationRequested();
            throw new InvalidDataException("本地包已更换，请重新检查更新");
        }
        return staged;
    },token);
}
