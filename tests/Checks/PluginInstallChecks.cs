using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using GamePilot.Core;
using GamePilot.Core.Marketplace;
using GamePilot.Sdk;

internal static class PluginInstallChecks
{
    public static async Task Smoke(string folder,string fingerprint)
    {
        var board=new ReviewBoard(Path.Combine(folder,"policy"));
        bool Allowed(Plugin p)=>board.Status(MarketRelease.From(p,ReleaseSource.Installed)).Allowed;
        var root=Path.Combine(folder,"managed");
        var store=new PluginStore(root,[],Console.WriteLine);
        foreach(var name in new[]{"Examplelibrary","BrokenUpgrade"})
        {
            using var item=PluginArchive.Stage(Path.Combine(folder,name+".gppkg"),store.Scratch);
            if(item.Plugin.Info.Id!="Examplelibrary"||item.Plugin.Proof!.Fingerprint!=fingerprint)
                throw new InvalidDataException("Unexpected fixture");
            var r=MarketRelease.From(item.Plugin,ReleaseSource.Archive);
            if(board.Status(r).Developer==null)
            {
                board.Decide(r,ReviewAction.Apply,"local test");
                board.Decide(r,ReviewAction.Admit,"local test");
            }
            board.Decide(r,ReviewAction.Submit,"local test");
            board.Decide(r,ReviewAction.Approve,"local test");
            store.Install([item],[]);
            var installed=store.Installed.Single();
            bool ok;
            try{await Plugins.Run(installed,[],"",default,allowLaunch:Allowed);ok=true;}
            catch(InvalidDataException){ok=false;}
            if(ok!=(name=="Examplelibrary"))throw new Exception("Unexpected fixture result");
            store.FirstResult(installed,ok,[]);
        }
        var restored=new PluginStore(root,[],Console.WriteLine).Installed.Single();
        if(restored.Info.PluginVersion!="1.0.0" || (await Plugins.Run(restored,[],"",default,allowLaunch:Allowed)).Api!=1)
            throw new Exception("Upgrade did not revert");
        Console.WriteLine("PASS failed first launch restored working executable after restart");
        using var session=PluginArchive.Stage(Path.Combine(folder,"Examplesession.gppkg"),store.Scratch);
        var stream=MarketRelease.From(session.Plugin,ReleaseSource.Archive);
        board.Decide(stream,ReviewAction.Submit,"local test");
        board.Decide(stream,ReviewAction.Approve,"local test");
        using var live=new Sessions{AllowLaunch=Allowed};
        var game=new Game("demo","Demo","",1,0,true);
        var prefs=new Preferences{Detect=true};
        live.Sync([game],[session.Plugin],prefs);
        for(int i=0;i<60 && live.Data(game.Id,stream.Info.Id)==null;i++)await Task.Delay(100);
        if(live.Data(game.Id,stream.Info.Id)==null)throw new Exception("No active worker");
        board.Decide(MarketRelease.From(restored,ReleaseSource.Installed),ReviewAction.RevokeKey,"local test");
        live.Sync([game],[session.Plugin],prefs);
        if(live.Count!=0||live.Data(game.Id,stream.Info.Id)!=null)throw new Exception("Revoked worker still visible");
        Console.WriteLine("PASS key revocation detaches running session");
        try{await Plugins.Run(restored,[],"",default,allowLaunch:Allowed);throw new Exception("Revoked rollback executed");}
        catch(InvalidDataException e) when(e.Message.Contains("未获准")){Console.WriteLine("PASS revocation blocks restored executable");}
        try{await Plugins.Run(restored,[],"",default);throw new Exception("Worker allowed without policy");}
        catch(InvalidDataException e) when(e.Message.Contains("未获准")){Console.WriteLine("PASS third party denied without policy");}
    }

    public static void Run(string dir,Action<bool,string> check)
    {
        var lab=Directory.CreateDirectory(Path.Combine(dir,"package-lab")).FullName;
        var root=Path.Combine(lab,"store");
        var notes=new List<string>();
        PluginStore Load()=>new(root,[],notes.Add);
        var store=Load();
        using var publisher=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var alternate=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key=Convert.ToHexString(SHA256.HashData(publisher.ExportSubjectPublicKeyInfo()));
        PluginDependency Needs(string id)=>new(id,"1.0.0","2.0.0",key);
        string Build(string id,string version,PluginDependency? dependency=null,bool other=false)
        {
            var src=Directory.CreateDirectory(Path.Combine(lab,Guid.NewGuid().ToString("N"))).FullName;
            var m=new Manifest(id,id,"fixture",1,"library"){
                Publisher="Fixture",PluginVersion=version,MinHost="0.7.5",MaxHostExclusive="1.0.0",
                Permissions=["library.read"],Dependencies=dependency==null?null:[dependency]
            };
            File.WriteAllText(Path.Combine(src,"plugin.json"),JsonSerializer.Serialize(m));
            File.WriteAllText(Path.Combine(src,"GamePilot."+id+".exe"),"signed fixture, not launched");
            new PluginPackage(src).Sign(other?alternate:publisher);
            var file=src+".gppkg";
            PluginArchive.Pack(src,file);
            return file;
        }
        static bool Refuses(Action action)
        {
            try{action();return false;}
            catch(Exception e) when(e is IOException or InvalidDataException or CryptographicException){return true;}
        }
        StagedPlugin Stage(string path)=>PluginArchive.Stage(path,store.Scratch);
        Plugin Get(string id)=>store.Installed.Single(p=>p.Info.Id==id);
        var a1=Build("Foundation","1.0.0");
        var b1=Build("Dashboard","1.0.0",Needs("Foundation"));
        using var a=Stage(a1);
        using var b=Stage(b1);
        check(Refuses(()=>store.Review([b],[])),"missing package dependency blocked");
        using var circular=Stage(Build("Foundation","1.0.0",Needs("Dashboard")));
        check(Refuses(()=>store.Review([circular,b],[])),"cyclic dependency blocked");
        using var wrong=Stage(Build("Foundation","1.0.0",null,true));
        check(Refuses(()=>store.Review([wrong,b],[])),"dependency requires expected publisher");
        store.Review([b,a],[]);
        check(Load().Installed.Count==0,"inspection does not install or execute");
        store.Install([b,a],[]);
        check(store.Installed.Count==2 && store.Pending(Get("Dashboard")),"order-independent atomic install");
        foreach(var p in store.Installed.ToArray())store.Confirm(p);
        var stale=Load();
        store=Load();
        check(!store.Pending(Get("Foundation")) && !Get("Dashboard").Approved(new Preferences()),"restart preserves state without granting trust");
        check(Refuses(()=>store.Remove("Foundation",[])),"reverse dependency prevents removal");
        using var old=Stage(a1);
        check(Refuses(()=>store.Install([old],[])),"same version blocked");
        using var replacement=Stage(Build("Foundation","1.1.0",null,true));
        check(Refuses(()=>store.Install([replacement],[])),"upgrade cannot change publisher");
        using var incompatible=Stage(Build("Foundation","2.0.0"));
        check(Refuses(()=>store.Install([incompatible],[])),"upgrade cannot break dependent version bounds");
        var a2=Build("Foundation","1.1.0");
        using var bad=Stage(a2);
        using var sibling=Stage(Build("Dashboard","1.1.0",Needs("Foundation")));
        File.AppendAllText(bad.Plugin.Binary,"change after review");
        check(Refuses(()=>store.Install([sibling,bad],[])) && Load().Installed.All(p=>p.Info.PluginVersion=="1.0.0"),
            "late package verification failure leaves whole batch unchanged");
        using var upgrade=Stage(a2);
        var original=Get("Dashboard").Binary;
        store.Install([upgrade],[]);
        check(Get("Dashboard").Binary==original && Get("Foundation").Info.PluginVersion=="1.1.0",
            "upgrade only the selected plugin");
        check(Refuses(()=>stale.Remove("Dashboard",[])),"stale writer cannot replace newer registry");
        store.Restore("Foundation",[]);
        check(Load().Installed.All(p=>p.Info.PluginVersion=="1.0.0"),"manual rollback persisted");
        using var again=Stage(a2);
        store.Install([again],[]);
        File.AppendAllText(Get("Foundation").Binary,"late disk damage");
        store=Load();
        check(Get("Foundation").Info.PluginVersion=="1.0.0" && notes.Count>0,"startup recovers damaged installation");
        using var pairA=Stage(a2);
        using var pairB=Stage(Build("Dashboard","1.1.0",Needs("Foundation")));
        store.Install([pairB,pairA],[]);
        store.Restore("Dashboard",[]);
        check(store.Installed.All(p=>p.Info.PluginVersion=="1.0.0"),"coordinated upgrade reverts as one batch");
        store.Remove("Dashboard",[]);
        store.Remove("Foundation",[]);
        check(Load().Installed.Count==0,"dependency-safe uninstall persisted");
        var broken=Path.Combine(lab,"broken.gppkg");
        File.Copy(a1,broken);
        using(var zip=ZipFile.Open(broken,ZipArchiveMode.Update))
            zip.GetEntry("GamePilot.Plugin.v1/plugin.sig")!.Delete();
        check(Refuses(()=>Stage(broken).Dispose()),"unsigned archive rejected");
        check(!Directory.EnumerateFileSystemEntries(store.Scratch).Any(x=>!new[]{circular,wrong,old,replacement,incompatible}
            .Any(p=>Path.GetDirectoryName(p.Plugin.Binary)==x)),"failed extraction cleaned up");
    }
}
