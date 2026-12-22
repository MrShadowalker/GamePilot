using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GamePilot.Core;
using GamePilot.Core.Marketplace;
using GamePilot.Sdk;

try
{
    switch(args)
    {
        case ["new",var kind,var id,var publisher,var destination]:
            Create(kind,id,publisher,destination);
            break;
        case ["keygen",var path]:
            using(var key=ECDsa.Create(ECCurve.NamedCurves.nistP256))
            {
                var raw=key.ExportPkcs8PrivateKey();
                try
                {
                    var wrapped=ProtectedData.Protect(raw,null,DataProtectionScope.CurrentUser);
                    using var output=new FileStream(KeyFile(path),FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    output.Write(wrapped);
                }
                finally{CryptographicOperations.ZeroMemory(raw);}
                Console.WriteLine("Publisher SHA-256 "+Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo())));
            }
            break;
        case ["sign",var dir,var path]:
            var package=new PluginPackage(dir);
            using(var key=ECDsa.Create())
            {
                var raw=ProtectedData.Unprotect(File.ReadAllBytes(KeyFile(path)),null,DataProtectionScope.CurrentUser);
                try{key.ImportPkcs8PrivateKey(raw,out _);}
                finally{CryptographicOperations.ZeroMemory(raw);}
                package.Sign(key);
            }
            Describe(package.Verify());
            break;
        case ["pack",var dir,var output]:
            PluginArchive.Pack(dir,output);
            Console.WriteLine("Created "+output);
            break;
        case ["inspect",var file]:
            using(var staged=PluginArchive.Stage(file,Path.GetTempPath()))
            {
                Describe(staged.Plugin);
                var m=staged.Plugin.Info;
                Console.WriteLine($"Host [{m.MinHost}, {m.MaxHostExclusive}) · {staged.Size} bytes");
                foreach(var dep in m.Dependencies??[])Console.WriteLine($"{dep.Id} [{dep.MinVersion}, {dep.MaxVersionExclusive}) {dep.PublisherKey}");
            }
            break;
        case ["check",var dir]:
            var candidate=new PluginPackage(dir);
            Console.WriteLine($"Manifest OK (signature not checked) {candidate.Info.Id} · {candidate.Info.PluginVersion} · {candidate.Digest}");
            break;
        case ["verify",var dir]:
            Describe(new PluginPackage(dir).Verify());
            break;
        case ["rotate",var code,var previous,var successor,var destination]:
            using(var oldKey=ReadKey(previous))
            using(var newKey=ReadKey(successor))
            {
                var transfer=KeyTransfer.Create(Guid.Parse(code),oldKey,newKey);
                transfer.Verify();
                WriteDocument(destination,transfer);
            }
            break;
        case ["audit",var archive,var ticket,var fingerprint,var keyPath,var destination]:
            using(var source=File.OpenRead(archive))
            using(var sample=PluginArchive.Stage(archive,Path.GetTempPath()))
            {
                var proof=sample.Plugin.Proof!;
                if(proof.Fingerprint!=fingerprint)throw new InvalidDataException("公钥不匹配");
                var test=PackageInspection.Inspect(sample);
                bool passed=false;
                if(test.Passed)
                {
                    try{await DebugPlugin(sample.Plugin,false);passed=true;}
                    catch(Exception){Console.Error.WriteLine("隔离试运行未通过");}
                }
                var receipt=new AuditReceipt(Guid.Parse(ticket),Convert.ToHexString(SHA256.HashData(source)),
                    proof.Fingerprint,proof.Digest,ReleaseFeed.Current.ToString(),DateTimeOffset.UtcNow,passed,
                    passed?"隔离首帧通过":test.Passed?"隔离首帧失败":"静态检查未通过");
                using var signer=ReadKey(keyPath);
                if(SignedDocument.Fingerprint(signer.ExportSubjectPublicKeyInfo())==fingerprint)
                    throw new InvalidDataException("审核与开发者密钥必须独立");
                WriteDocument(destination,SignedDocument.Create(signer,"audit",receipt));
                Console.WriteLine(receipt.Result);
            }
            break;
        case ["debug",var dir,var fingerprint]:
            var plugin=new PluginPackage(dir).Verify();
            if(plugin.Proof!.Fingerprint!=fingerprint)throw new InvalidDataException("发布者指纹不匹配");
            Describe(plugin);
            await DebugPlugin(plugin);
            break;
        case ["index",var root,var output]:
            var map=new Dictionary<string,string>();
            foreach(var name in PluginPolicy.Bundled)
            {
                var item=new PluginPackage(Path.Combine(root,PluginPolicy.Folder(name),name));
                if(item.Info.Id!=name || item.Info.Publisher!="GamePilot")throw new InvalidDataException("内置清单错误");
                map.Add(name,item.Digest);
                item.Verify(map);
            }
            File.WriteAllText(output,JsonSerializer.Serialize(map));
            break;
        default:
            Console.WriteLine("""
                GamePilot.PluginKit
                new <library|report|session> <Id> <publisher> <new-project-directory>
                keygen <new-key.dpapi>
                check <package>
                sign <package> <key.dpapi>
                verify <package>
                pack <signed-directory> <new-file.gppkg>
                inspect <file.gppkg>
                rotate <publisher-code> <old.dpapi> <new.dpapi> <transfer.json>
                audit <file.gppkg> <ticket> <expected-publisher-SHA256> <review.dpapi> <result.json>
                debug <package> <expected-publisher-SHA256>
                """);
            return args.Length==0?0:2;
    }
    return 0;
}
catch(Exception e)
{
    Console.Error.WriteLine(e is CryptographicException?"密钥或签名不可用":e.Message);
    return 1;
}

static void WriteDocument<T>(string path,T record)
{
    using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
    JsonSerializer.Serialize(output,record,new JsonSerializerOptions(JsonSerializerDefaults.Web));
}

static ECDsa ReadKey(string path)
{
    var key=ECDsa.Create();
    var raw=ProtectedData.Unprotect(File.ReadAllBytes(KeyFile(path)),null,DataProtectionScope.CurrentUser);
    try{key.ImportPkcs8PrivateKey(raw,out _);return key;}
    finally{CryptographicOperations.ZeroMemory(raw);}
}

static string KeyFile(string path)=>Path.GetExtension(path).Equals(".dpapi",StringComparison.OrdinalIgnoreCase)
    ?path:throw new InvalidDataException("请使用 .dpapi 密钥文件");

static void Describe(Plugin p)
{
    Console.WriteLine($"{p.Info.Name} {p.Info.PluginVersion} · API {p.Info.Api} · {p.Info.Publisher}");
    Console.WriteLine("Publisher SHA-256 "+p.Proof!.Fingerprint);
    Console.WriteLine("Package SHA-256 "+p.Proof.Digest);
    Console.WriteLine("Permissions "+string.Join(", ",p.Info.Permissions!));
}

static void Create(string kind,string id,string publisher,string destination)
{
    if(kind is not ("library" or "session" or "report")||PluginPolicy.Reserved(id)||Directory.Exists(destination))
        throw new InvalidDataException("请使用有效模板、非保留标识和新目录");
    var session=kind=="session";
    var m=new Manifest(id,id,"GamePilot 插件",session?2:1,kind,Requires:session?[Topics.Clock]:null){
        Publisher=publisher,PluginVersion="1.0.0",MinHost=ReleaseFeed.Current.ToString(3),MaxHostExclusive="1.0.0",
        PlayerOptions=session?[new("format","计时格式",["short","long"])]:null
    };
    m=m with{Permissions=PluginPolicy.Required(m)};
    PluginPolicy.Validate(m,ReleaseFeed.Current);
    using var template=new StreamReader(typeof(Program).Assembly.GetManifestResourceStream(kind)!);
    Directory.CreateDirectory(destination);
    string At(string name)=>Path.Combine(destination,name);
    File.WriteAllText(At("Program.cs"),template.ReadToEnd());
    File.WriteAllText(At("plugin.json"),JsonSerializer.Serialize(m,new JsonSerializerOptions{
        WriteIndented=true,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull}));
    File.Copy(typeof(Manifest).Assembly.Location,At("GamePilot.Sdk.dll"));
    File.WriteAllText(At(id+".csproj"),$"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net8.0</TargetFramework>
            <OutputType>Exe</OutputType>
            <AssemblyName>GamePilot.{id}</AssemblyName>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
          </PropertyGroup>
          <ItemGroup>
            <Reference Include="GamePilot.Sdk"><HintPath>GamePilot.Sdk.dll</HintPath></Reference>
            <None Update="plugin.json" CopyToOutputDirectory="PreserveNewest" />
          </ItemGroup>
        </Project>
        """);
    Console.WriteLine($"Created {id} · {kind}");
}

static async Task DebugPlugin(Plugin plugin,bool show=true)
{
    var game=new Game(plugin.Info.GameIds?.FirstOrDefault()??"demo","Sample","",1024,0,true);
    if(plugin.Info.Scope=="session")
    {
        using var live=new Sessions{AllowLaunch=p=>p.Proof==plugin.Proof};
        live.Sync([game],[plugin],new Preferences());
        for(int i=0;i<60;i++)
        {
            if(live.Data(game.Id,plugin.Info.Id) is {} frame){if(show)Console.WriteLine(JsonSerializer.Serialize(frame));return;}
            await Task.Delay(100);
        }
        throw new InvalidDataException(live.State(game.Id,plugin.Info.Id)+" · 调试只提供 core.session");
    }
    var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".json");
    try
    {
        File.WriteAllText(file,"[{\"complete\":true}]");
        var result=await Plugins.Run(plugin,[game],file,default,allowLaunch:p=>p.Proof==plugin.Proof);
        if(show)Console.WriteLine(JsonSerializer.Serialize(result));
    }
    finally{File.Delete(file);}
}
