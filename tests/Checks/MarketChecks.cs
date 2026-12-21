using GamePilot.Core;
using GamePilot.Core.Marketplace;
using GamePilot.Sdk;
using System.Security.Cryptography;
using System.Text.Json;

internal static class MarketChecks
{
    public static async Task Run(string dir,Action<bool,string> check)
    {
        var lab=Directory.CreateDirectory(Path.Combine(dir,"market")).FullName;
        using var publisher=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string Package(string version,bool alt=false,string notes="更新",bool needs=false)
        {
            var src=Directory.CreateDirectory(Path.Combine(lab,Guid.NewGuid().ToString("N"))).FullName;
            var manifest=new Manifest("Example","Demo","fixture",1,"library"){
                PluginVersion=version,Publisher="Fixture",MinHost="0.7.5",MaxHostExclusive="1.0.0",
                Permissions=["library.read"],ReleaseNotes=notes,PublisherBio="Studio",ReleaseDate="2026-01-01",
                Dependencies=needs?[new("Rally","1.0.0","2.0.0","GamePilot")]:null
            };
            File.WriteAllText(Path.Combine(src,"plugin.json"),JsonSerializer.Serialize(manifest));
            File.WriteAllText(Path.Combine(src,"GamePilot.Example.exe"),"inert test file");
            new PluginPackage(src).Sign(alt?other:publisher);
            PluginArchive.Pack(src,src+".gppkg");
            return src+".gppkg";
        }
        var store=new PluginStore(Path.Combine(lab,"managed"),[],_=>{});
        var market=new OfflineMarket(Path.Combine(lab,"catalog"));
        var old=Package("1.9.0");
        var latest=Package("1.10.0");
        var first=await market.ImportAsync(old,default);
        var next=await market.ImportAsync(latest,default);
        await market.ImportAsync(latest,default);
        var alternate=await market.ImportAsync(Package("2.0.0",true),default);
        File.WriteAllText(Path.Combine(market.Folder,"invalid.gppkg"),"invalid");
        var scan=await market.ScanAsync(default);
        check(scan.Releases.Count==3 && scan.Issues.Count==1 && File.Exists(old),"Market deduplicates and isolates broken packages");
        check(MarketCatalog.Build([],[],[first],_=>false).Single().CanInstall,"Standalone market install");
        using(var stage=await market.StageAsync(first,store.Scratch,default))store.Install([stage],[]);
        store.FirstResult(store.Installed.Single(),true,[]);
        List<MarketListing> Build(IEnumerable<MarketRelease> files)=>MarketCatalog.Build(store.Installed.ToList(),[],files,store.Managed);
        var listings=Build(scan.Releases);
        var offer=listings.Single(x=>x.Update);
        check(offer.Candidate?.Proof==next.Proof && offer.History.Count==2 && offer.Latest.Info.PublisherBio=="Studio","Numeric update order and signed publisher metadata");
        check(listings.Count==2 && listings.Single(x=>x.Key==alternate.Key).Blocked!=null,"Same publisher label with different keys stays separate");
        check(MarketCatalog.Build(store.Installed.ToList(),[],[next],_=>false).Single().Blocked!=null,"Manual plugins cannot be overwritten");
        var conflict=await market.ImportAsync(Package("1.10.0",notes:"different"),default);
        check(Build([next,conflict]).Single().Blocked!=null,"Conflicting release blocked");
        ReviewChecks.Run(Path.Combine(lab,"reviews"),first,next,conflict,alternate,check);
        var missing=await market.ImportAsync(Package("1.11.0",needs:true),default);
        check(Build([missing]).Single().Blocked!=null,"Missing market dependency blocks install");
        using(var stage=await market.StageAsync(next,store.Scratch,default))store.Install([stage],[]);
        var previous=store.HistoryReader()().Select(p=>MarketRelease.From(p,ReleaseSource.Previous));
        var updated=Build(previous.Append(next)).Single();
        check(!updated.Update && updated.History.Last().Source==ReleaseSource.Previous,"Previous slot visible after upgrade");
        File.Copy(old,next.Artifact!,true);
        bool refused=false;
        try{using var staged=await market.StageAsync(next,store.Scratch,default);}
        catch(InvalidDataException){refused=true;}
        check(refused,"Replaced market artifact rejected before confirmation");
        var access=new OfflineEntitlements();
        check((await access.CheckAsync(next.Offer,default)).State==AccessState.Free &&
            (await access.CheckAsync((next with{PaidSku="sku"}).Offer,default)).State==AccessState.Unavailable,"Offline paid access unavailable");
        var db=new LocalStore(Path.Combine(lab,"profile"));
        var prefs=db.Read().Settings;
        prefs.PluginShelf.Toggle(first.Key);
        prefs.PluginShelf.Rate(first.Key,4);
        db.Save(prefs);
        var shelf=db.Read().Settings.PluginShelf;
        check(shelf.Favorites.SetEquals([next.Key]) && shelf.Ratings[next.Key]==4 && !shelf.Ratings.ContainsKey(alternate.Key),"Local favorites and ratings survive upgrade and reload");
        shelf.Toggle(next.Key);
        shelf.Rate(next.Key,0);
        check(shelf.Favorites.Count==0 && shelf.Ratings.Count==0,"Clear rating and favorite");
    }
}
