using GamePilot.Sdk;

namespace GamePilot.Core.Marketplace;

public sealed record MarketOffer(string ProductId,string? PaidSku=null);
public enum AccessState { Free, Owned, PurchaseRequired, Unavailable }
public sealed record Entitlement(AccessState State,DateTimeOffset? Expires=null);
public interface IEntitlementProvider
{
    Task<Entitlement> CheckAsync(MarketOffer offer,CancellationToken token);
    Task<Uri> BeginCheckoutAsync(MarketOffer offer,CancellationToken token);
}
public sealed class OfflineEntitlements:IEntitlementProvider
{
    public Task<Entitlement> CheckAsync(MarketOffer offer,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new Entitlement(offer.PaidSku==null?AccessState.Free:AccessState.Unavailable));
    }
    public Task<Uri> BeginCheckoutAsync(MarketOffer offer,CancellationToken token)=>
        Task.FromException<Uri>(new NotSupportedException("离线市场不支持付款"));
}

// A distributor delivers bytes, never an executable or an authority to run it.
public interface IPackageDistributor
{
    Task<StagedPlugin> StageAsync(MarketRelease release,string scratch,CancellationToken token);
}
public interface IMarketSource
{
    Task<MarketScan> ScanAsync(CancellationToken token);
}
public sealed record MarketScan(IReadOnlyList<MarketRelease> Releases,IReadOnlyList<string> Issues);
public enum ReleaseSource { Installed, Bundled, Archive, Previous }
public sealed record MarketRelease(Manifest Info,PluginProof Proof,ReleaseSource Source,string? Artifact=null,string? PaidSku=null)
{
    public string Key=>Proof.Fingerprint+"/"+Info.Id;
    public Version Number=>Version.Parse(Info.PluginVersion!);
    public MarketOffer Offer=>new(Key,PaidSku);
    public static MarketRelease From(Plugin p,ReleaseSource source)=>new(p.Info,p.Proof!,source);
}

public sealed class MarketShelf
{
    public HashSet<string> Favorites {get;set;}=[];
    public Dictionary<string,int> Ratings {get;set;}=new();
    public void Validate()
    {
        if(Favorites==null||Ratings==null||Favorites.Any(string.IsNullOrWhiteSpace)||
            Ratings.Any(pair=>string.IsNullOrWhiteSpace(pair.Key)||pair.Value is <1 or >5))
            throw new InvalidDataException("插件市场本地偏好无效");
    }
    public void Toggle(string key){if(!Favorites.Remove(key))Favorites.Add(key);}
    public void Rate(string key,int value)
    {
        if(value is <0 or >5)throw new ArgumentOutOfRangeException(nameof(value));
        if(value==0)Ratings.Remove(key);else Ratings[key]=value;
    }
}
