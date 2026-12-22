using GamePilot.Core;
using GamePilot.Core.Marketplace;
using GamePilot.Core.Analytics;
using GamePilot.Sdk;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;

internal static class DistributionTests
{
    public static async Task Run(string lab)
    {
        var origin=new Uri("https://127.0.0.1:5187/");
        using var http=new HttpClient(LocalTls.Handler()){BaseAddress=origin};
        var policy=new ReviewBoard(Path.Combine(lab,"policy"));
        var other=new ReviewBoard(Path.Combine(lab,"second"));
        using var client=new DistributionClient(origin,policy);
        using var device=new DistributionClient(origin,other);
        const string mine="api/me/market",desk="api/admin/market";
        async Task<JsonElement> Request(string role,string url,int expected=200,object? body=null)
        {
            using var req=new HttpRequestMessage(body==null?HttpMethod.Get:HttpMethod.Post,url);
            var variable=role switch{"player"=>"GP_TEST_PLAYER","manager"=>"GP_TEST_ADMIN",_=>"GP_VIEW_KEY"};
            if(role!="")req.Headers.Authorization=new("Basic",Convert.ToBase64String(Encoding.ASCII.GetBytes(role+":"+Environment.GetEnvironmentVariable(variable))));
            req.Headers.Add("X-GamePilot-Local","1");
            if(body is byte[] bytes)
            {
                req.Content=new ByteArrayContent(bytes);
                req.Content.Headers.ContentType=new("application/octet-stream");
            }
            else if(body!=null)req.Content=JsonContent.Create(body);
            using var response=await http.SendAsync(req);
            if((int)response.StatusCode!=expected)throw new Exception($"{role} {url} expected {expected}, got {response.StatusCode}");
            Console.WriteLine($"PASS {role} {url} {expected}");
            return expected==200?await response.Content.ReadFromJsonAsync<JsonElement>():default;
        }
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] Pack(string version,Guid code,string id="Trail")
        {
            var src=Directory.CreateDirectory(Path.Combine(lab,Guid.NewGuid().ToString("N"))).FullName;
            var info=new Manifest(id,"赛段笔记","在游戏库中标记练习赛段。",1,"library"){
                Publisher="Fixture Studio",PluginVersion=version,PublisherCode=code,Permissions=["library.read"],
                MinHost="0.7.5",MaxHostExclusive="1.0.0",ReleaseNotes="支持按游戏整理练习记录。"};
            File.WriteAllText(Path.Combine(src,"plugin.json"),JsonSerializer.Serialize(info));
            foreach(var file in Directory.GetFiles(Path.Combine(lab,"sample")))
            {
                var name=Path.GetFileName(file);
                if(name=="plugin.json")continue;
                File.Copy(file,Path.Combine(src,name.EndsWith(".exe")?"GamePilot."+id+".exe":name));
            }
            new PluginPackage(src).Sign(key);
            PluginArchive.Pack(src,src+".gppkg");
            return File.ReadAllBytes(src+".gppkg");
        }
        async Task TestWorker(Guid id)
        {
            var listing=await Request("manager",desk);
            var item=listing.GetProperty("items").EnumerateArray().Single(i=>i.GetProperty("ticket").GetGuid()==id);
            var fp=item.GetProperty("fingerprint").GetString()!;
            using var req=new HttpRequestMessage(HttpMethod.Get,desk+"/"+id);
            req.Headers.Authorization=new("Basic",Convert.ToBase64String(Encoding.ASCII.GetBytes("manager:"+Environment.GetEnvironmentVariable("GP_TEST_ADMIN"))));
            using var response=await http.SendAsync(req);
            response.EnsureSuccessStatusCode();
            var archive=Path.Combine(lab,id+".gppkg");
            var output=archive+".json";
            await File.WriteAllBytesAsync(archive,await response.Content.ReadAsByteArrayAsync());
            var start=new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("GP_TEST_RUNTIME")!){UseShellExecute=false,CreateNoWindow=true};
            start.ArgumentList.Add(Environment.GetEnvironmentVariable("GP_TEST_KIT")!);
            foreach(var arg in new[]{"audit",archive,id.ToString(),fp,Path.Combine(lab,"review.dpapi"),output})start.ArgumentList.Add(arg);
            foreach(var name in start.Environment.Keys.Where(k=>k.StartsWith("GP_")||k=="PGPASSWORD").ToArray())start.Environment.Remove(name);
            using var process=System.Diagnostics.Process.Start(start)!;
            await process.WaitForExitAsync();
            if(process.ExitCode!=0)throw new Exception("Audit process failed");
            var doc=JsonSerializer.Deserialize<SignedDocument>(File.ReadAllText(output),new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            await Request("manager",desk+"/"+id+"/audit",400,doc with{Signature=new byte[64]});
            await Request("manager",desk+"/"+id+"/audit",204,doc);
        }
        await Request("",desk,401);
        await Request("viewer",desk,403);
        await Request("player",desk,403);
        await Request("player",mine+"/enroll",204,new{});
        var code=(await Request("player",mine)).GetProperty("code").GetGuid();
        await Request("player",mine+"/upload",403,Pack("1.0.0",Guid.NewGuid()));
        await Request("player",mine+"/upload",400,new byte[80]);
        var package=Pack("1.0.0",code);
        var ticket=(await Request("player",mine+"/upload",200,package)).GetProperty("ticket").GetGuid();
        await Request("player",mine+"/upload",409,package);
        await Request("","api/catalog/"+ticket,404);
        var approval=new{action="approve",reason="reviewed fixture"};
        await Request("player",mine+"/"+ticket,403,approval);
        await Request("manager",desk+"/"+ticket,409,approval);
        await TestWorker(ticket);
        await Request("manager",desk+"/"+ticket,204,approval);
        await Request("manager",desk+"/"+ticket,409,approval);
        var entry=(await client.ListAsync(default)).Single();
        var challenge=Guid.NewGuid();
        var raw=await http.GetFromJsonAsync<SignedDocument>("api/catalog?challenge="+challenge);
        var pin=Environment.GetEnvironmentVariable("GP_CATALOG_PIN")!;
        if(raw!.Read<CatalogSnapshot>("catalog",pin).Challenge!=challenge)throw new Exception("Bad challenge");
        try{(raw with{Signature=new byte[64]}).Read<CatalogSnapshot>("catalog",pin);throw new Exception("Bad signature accepted");}
        catch(InvalidDataException){}
        Console.WriteLine("PASS signed challenge and invalid catalog signature");
        var localStore=new PluginStore(Path.Combine(lab,"managed"),[],_=>{}){Successor=policy.Successor};
        var store=new OfflineMarket(Path.Combine(lab,"imported"));
        try{await client.FetchAsync(entry with{Sha="invalid"},store,default);throw new Exception("digest mismatch accepted");}
        catch(InvalidDataException){}
        using var partial=new HttpRequestMessage(HttpMethod.Get,"api/catalog/"+ticket);
        partial.Headers.Range=new(0,1023);
        using var ranged=await http.SendAsync(partial);
        if((int)ranged.StatusCode!=206)throw new Exception("Missing range");
        var cache=Directory.CreateDirectory(Path.Combine(store.Folder,"..","partial"));
        await File.WriteAllBytesAsync(Path.Combine(cache.FullName,entry.Sha+".gppkg"),await ranged.Content.ReadAsByteArrayAsync());
        var imported=await client.FetchAsync(entry,store,default);
        if(imported.Proof.Digest!=entry.Digest||(await store.ScanAsync(default)).Releases.Count!=1)throw new Exception("Import failed");
        try{policy.AcceptCatalog(raw,challenge,pin);throw new Exception("Previous signed snapshot accepted");}
        catch(InvalidDataException){}
        Console.WriteLine("PASS older signed snapshot rejected");
        using(var staged=await store.StageAsync(imported,localStore.Scratch,default))localStore.Install([staged],[]);
        localStore.FirstResult(localStore.Installed.Single(),true,[]);
        Console.WriteLine("PASS desktop HTTPS import and digest validation");
        await Request("manager",desk+"/"+ticket,204,new{action="remove",reason="remove fixture"});
        await Request("","api/catalog/"+ticket,404);
        async Task<Guid> Send(string version)=>(await Request("player",mine+"/upload",200,Pack(version,code))).GetProperty("ticket").GetGuid();
        await Request("player",mine+"/"+await Send("1.1.0"),204,new{action="withdraw",reason="incorrect notes"});
        await Request("manager",desk+"/"+await Send("1.2.0"),204,new{action="reject",reason="update notes"});
        var active=await Send("1.3.0");
        await TestWorker(active);
        await Request("manager",desk+"/"+active,204,approval);
        await device.ListAsync(default);
        using var successor=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var transfer=KeyTransfer.Create(code,key,successor);
        await Request("player",mine+"/rotate",400,transfer with{New=transfer.Old});
        await Request("player",mine+"/rotate",204,transfer);
        await Request("player",mine+"/rotate",409,transfer);
        await Request("player",mine+"/upload",409,Pack("1.3.1",code));
        await Request("manager",desk+"/"+active,204,new{action="revoke",reason="retired key"});
        await Request("","api/catalog/"+active,404);
        await Request("player",mine+"/upload",409,Pack("1.4.0",code));
        await client.ListAsync(default);
        await device.ListAsync(default);
        if(policy.Status(imported).Developer!=ReviewAction.RevokeKey ||
            new ReviewBoard(Path.Combine(lab,"second")).Status(imported).Developer!=ReviewAction.RevokeKey)
            throw new Exception("Revocation not persisted");
        Console.WriteLine("PASS two independent device policies and restart");
        key.ImportParameters(successor.ExportParameters(true));
        var rotated=await Send("1.5.0");
        await TestWorker(rotated);
        await Request("manager",desk+"/"+rotated,204,approval);
        var newer=await client.FetchAsync((await client.ListAsync(default)).Single(),store,default);
        if(!policy.Successor(imported.Proof.Fingerprint,newer))throw new Exception("Missing successor");
        using(var staged=await store.StageAsync(newer,localStore.Scratch,default))localStore.Install([staged],[]);
        if(localStore.Installed.Single().Proof!=newer.Proof)throw new Exception("Rotation upgrade");
        Console.WriteLine("PASS managed upgrade after verified key transfer");
        await Request("manager",desk+"/cleanup",200,new{});
        await Request("manager",desk+"/storage");
        using var second=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        key.ImportParameters(second.ExportParameters(true));
        await Request("player",mine+"/upload",200,Pack("1.0.0",code,"Batch"));
        File.WriteAllBytes(Path.Combine(lab,"demo.gppkg"),Pack("2.0.0",code,"Notes"));
    }
}
