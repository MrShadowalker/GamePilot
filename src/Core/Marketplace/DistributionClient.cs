using System.Net.Http.Json;
using System.Security.Cryptography;
using GamePilot.Core.Analytics;

namespace GamePilot.Core.Marketplace;

public record CatalogInfo(string Id,string Name,string Publisher,string PluginVersion,string Description);
public record CatalogItem(Guid Ticket,CatalogInfo Info,string Fingerprint,string Digest,string Sha,int Size);
public sealed class DistributionClient:IDisposable
{
    const int Limit=16*1024*1024;
    readonly HttpClient http;
    sealed record Index(CatalogItem[] Items);
    public DistributionClient(Uri origin)
    {
        if(origin.Scheme!="https"||!origin.IsLoopback||origin.UserInfo!=""||origin.PathAndQuery!="/")
            throw new ArgumentException("当前仅支持本机 HTTPS 目录");
        http=new(LocalTls.Handler()){BaseAddress=origin,Timeout=TimeSpan.FromSeconds(30),MaxResponseContentBufferSize=Limit};
    }
    public async Task<CatalogItem[]> ListAsync(CancellationToken ct)
    {
        using var response=await http.GetAsync("api/catalog",ct);
        response.EnsureSuccessStatusCode();
        var index=await response.Content.ReadFromJsonAsync<Index>(ct);
        if(index?.Items==null||index.Items.Any(x=>x?.Info==null||x.Size is <1 or >Limit||
            !Version.TryParse(x.Info.PluginVersion,out _)||x.Ticket==Guid.Empty))
            throw new InvalidDataException("目录格式无效");
        return index.Items.OrderBy(x=>x.Info.Id).ThenByDescending(x=>Version.Parse(x.Info.PluginVersion)).ToArray();
    }

    public async Task<MarketRelease> FetchAsync(CatalogItem item,OfflineMarket market,CancellationToken ct)
    {
        var bytes=await http.GetByteArrayAsync("api/catalog/"+item.Ticket,ct);
        if(bytes.Length!=item.Size||Convert.ToHexString(SHA256.HashData(bytes))!=item.Sha)
            throw new InvalidDataException("下载内容与目录摘要不符");
        var dir=Directory.CreateTempSubdirectory("gp-download-");
        try
        {
            var path=Path.Combine(dir.FullName,"download.gppkg");
            await File.WriteAllBytesAsync(path,bytes,ct);
            using var package=await Task.Run(()=>PluginArchive.Stage(path,dir.FullName),ct);
            var p=package.Plugin;
            if(p.Proof!.Digest!=item.Digest||p.Proof.Fingerprint!=item.Fingerprint||
                p.Info.Id!=item.Info.Id||p.Info.PluginVersion!=item.Info.PluginVersion||
                p.Info.Publisher!=item.Info.Publisher||p.Info.Name!=item.Info.Name)
                throw new InvalidDataException("清单与在线目录不一致");
            return await market.ImportAsync(path,ct);
        }
        finally{dir.Delete(true);}
    }
    public void Dispose()=>http.Dispose();
}
