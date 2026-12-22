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
        using var client=new DistributionClient(origin);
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
            File.WriteAllBytes(Path.Combine(src,"GamePilot."+id+".exe"),RandomNumberGenerator.GetBytes(12000));
            new PluginPackage(src).Sign(key);
            PluginArchive.Pack(src,src+".gppkg");
            return File.ReadAllBytes(src+".gppkg");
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
        await Request("manager",desk+"/"+ticket,204,approval);
        await Request("manager",desk+"/"+ticket,409,approval);
        var entry=(await client.ListAsync(default)).Single();
        var store=new OfflineMarket(Path.Combine(lab,"imported"));
        try{await client.FetchAsync(entry with{Sha="invalid"},store,default);throw new Exception("digest mismatch accepted");}
        catch(InvalidDataException){}
        var imported=await client.FetchAsync(entry,store,default);
        if(imported.Proof.Digest!=entry.Digest||(await store.ScanAsync(default)).Releases.Count!=1)throw new Exception("Import failed");
        Console.WriteLine("PASS desktop HTTPS import and digest validation");
        await Request("manager",desk+"/"+ticket,204,new{action="remove",reason="remove fixture"});
        await Request("","api/catalog/"+ticket,404);
        async Task<Guid> Send(string version)=>(await Request("player",mine+"/upload",200,Pack(version,code))).GetProperty("ticket").GetGuid();
        await Request("player",mine+"/"+await Send("1.1.0"),204,new{action="withdraw",reason="incorrect notes"});
        await Request("manager",desk+"/"+await Send("1.2.0"),204,new{action="reject",reason="update notes"});
        var active=await Send("1.3.0");
        await Request("manager",desk+"/"+active,204,approval);
        await Request("manager",desk+"/"+active,204,new{action="revoke",reason="retired key"});
        await Request("","api/catalog/"+active,404);
        await Request("player",mine+"/upload",409,Pack("1.4.0",code));
        using var second=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        key.ImportParameters(second.ExportParameters(true));
        File.WriteAllBytes(Path.Combine(lab,"demo.gppkg"),Pack("2.0.0",code,"Notes"));
    }
}
