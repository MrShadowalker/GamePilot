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
    readonly ReviewBoard board;
    readonly string pin;
    public DistributionClient(Uri origin,ReviewBoard policy)
    {
        if(origin.Scheme!="https"||!origin.IsLoopback||origin.UserInfo!=""||origin.PathAndQuery!="/")
            throw new ArgumentException("当前仅支持本机 HTTPS 目录");
        board=policy;
        pin=Environment.GetEnvironmentVariable("GP_CATALOG_PIN")?.ToUpperInvariant()??throw new InvalidDataException("未配置目录公钥指纹");
        http=new(LocalTls.Handler()){BaseAddress=origin,Timeout=TimeSpan.FromSeconds(30),MaxResponseContentBufferSize=Limit};
    }
    public async Task<CatalogItem[]> ListAsync(CancellationToken ct)
    {
        var challenge=Guid.NewGuid();
        using var response=await http.GetAsync("api/catalog?challenge="+challenge,ct);
        response.EnsureSuccessStatusCode();
        var doc=await response.Content.ReadFromJsonAsync<SignedDocument>(ct)??throw new InvalidDataException();
        return board.AcceptCatalog(doc,challenge,pin);
    }

    public async Task<MarketRelease> FetchAsync(CatalogItem item,OfflineMarket market,CancellationToken ct)
    {
        if(!(await ListAsync(ct)).Contains(item))throw new InvalidDataException("版本已变化或停止分发");
        var path=await Resume(item,market,ct);
        var dir=Directory.CreateTempSubdirectory("gp-download-");
        try
        {
            using var package=await Task.Run(()=>PluginArchive.Stage(path,dir.FullName),ct);
            var p=package.Plugin;
            if(p.Proof!.Digest!=item.Digest||p.Proof.Fingerprint!=item.Fingerprint||
                p.Info.Id!=item.Info.Id||p.Info.PluginVersion!=item.Info.PluginVersion||
                p.Info.Publisher!=item.Info.Publisher||p.Info.Name!=item.Info.Name)
                throw new InvalidDataException("清单与在线目录不一致");
            return await market.ImportAsync(path,ct);
        }
        finally{dir.Delete(true);File.Delete(path);}
    }
    async Task<string> Resume(CatalogItem item,OfflineMarket market,CancellationToken ct)
    {
        var cache=Directory.CreateDirectory(Path.Combine(market.Folder,"..","partial"));
        foreach(var stale in cache.EnumerateFiles("*.gppkg").Where(f=>f.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-7) &&
            f.Name.Length==70 && f.Name[..64].All(char.IsAsciiHexDigit)))stale.Delete();
        var path=Path.Combine(cache.FullName,item.Sha+".gppkg");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        var token=deadline.Token;
        await using(var output=new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,65536,true))
        {
            if(output.Length>=item.Size)output.SetLength(0);
            using var req=new HttpRequestMessage(HttpMethod.Get,"api/catalog/"+item.Ticket);
            if(output.Length!=0)
            {
                req.Headers.Range=new(output.Length,null);
                req.Headers.IfRange=new(new System.Net.Http.Headers.EntityTagHeaderValue("\""+item.Sha+"\""));
            }
            using var response=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,token);
            response.EnsureSuccessStatusCode();
            var headers=response.Content.Headers;
            if(response.StatusCode==System.Net.HttpStatusCode.OK)output.SetLength(0);
            else if(response.StatusCode!=System.Net.HttpStatusCode.PartialContent||
                headers.ContentRange?.From!=output.Length||headers.ContentRange.Length!=item.Size)
                throw new InvalidDataException("续传区间无效");
            if(headers.ContentLength!=item.Size-output.Length)throw new InvalidDataException("下载大小不符");
            output.Position=output.Length;
            await response.Content.CopyToAsync(output,token);
            output.Position=0;
            if(output.Length==item.Size&&Convert.ToHexString(await SHA256.HashDataAsync(output,token))==item.Sha)return path;
        }
        File.Delete(path);
        throw new InvalidDataException("下载内容与目录摘要不符");
    }
    public void Dispose()=>http.Dispose();
}
