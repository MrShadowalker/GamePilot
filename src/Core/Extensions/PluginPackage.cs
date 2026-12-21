using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GamePilot.Sdk;

namespace GamePilot.Core;

public sealed record PluginProof(string Digest,string Fingerprint,bool Bundled)
{
    public string Approval(string id)=>$"package-v1:{id}:{Fingerprint}:{Digest}";
    public string Namespace(string id)=>Bundled?id:"p"+Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(Fingerprint+"/"+id)))[..44];
}

public sealed class PluginPackage
{
    const string Signature="plugin.sig";
    sealed record Envelope(int Format,byte[] PublicKey,byte[] Signature);
    readonly byte[] inventory;
    public string DirectoryPath {get;}
    public Manifest Info {get;}
    public string Digest=>Convert.ToHexString(SHA256.HashData(inventory));
    public string Binary=>Path.Combine(DirectoryPath,"GamePilot."+Info.Id+".exe");

    public PluginPackage(string directory)
    {
        DirectoryPath=Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var hashes=new SortedDictionary<string,string>(StringComparer.Ordinal);
        byte[]? manifest=null;
        long total=0;
        int entries=0;
        void Visit(string folder,int depth)
        {
            if(depth>10 || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("目录过深或包含链接");
            foreach(var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if(++entries>1024 || entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException("包内项目过多或包含链接");
                if(entry is DirectoryInfo child){Visit(child.FullName,depth+1);continue;}
                var name=Path.GetRelativePath(DirectoryPath,entry.FullName).Replace('\\','/');
                if(name==Signature)continue;
                if(entry.Extension.ToLowerInvariant() is ".pfx" or ".pem" or ".key" or ".dpapi" or ".p12")
                    throw new InvalidDataException("请从插件目录移除密钥文件");
                using var file=File.OpenRead(entry.FullName);
                if((total+=file.Length)>268435456)throw new InvalidDataException("包超过 256 MiB");
                if(name=="plugin.json")
                {
                    if(file.Length>65536)throw new InvalidDataException("清单过大");
                    manifest=new byte[file.Length];
                    file.ReadExactly(manifest);
                    hashes.Add(name,Convert.ToHexString(SHA256.HashData(manifest)));
                }
                else hashes.Add(name,Convert.ToHexString(SHA256.HashData(file)));
            }
        }
        Visit(DirectoryPath,0);
        if(manifest==null)throw new InvalidDataException("缺少 plugin.json");
        Info=JsonSerializer.Deserialize<Manifest>(manifest)??throw new InvalidDataException("清单为空");
        PluginPolicy.Validate(Info,ReleaseFeed.Current);
        if(!hashes.ContainsKey(Path.GetFileName(Binary)))
            throw new InvalidDataException("目录、清单和可执行程序名称不一致");
        inventory=JsonSerializer.SerializeToUtf8Bytes(new{Format="GamePilot.Plugin.v1",Files=hashes});
    }

    public void Sign(ECDsa key)
    {
        if(PluginPolicy.Reserved(Info.Id))throw new InvalidDataException("不能为内置标识签发第三方包");
        var envelope=new Envelope(1,key.ExportSubjectPublicKeyInfo(),key.SignData(inventory,HashAlgorithmName.SHA256));
        var file=Path.Combine(DirectoryPath,Signature);
        var temp=file+"."+Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(envelope));
            File.Move(temp,file,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    public Plugin Verify(IReadOnlyDictionary<string,string>? bundled=null)
    {
        if(PluginPolicy.Reserved(Info.Id))
        {
            if(bundled==null || !bundled.TryGetValue(Info.Id,out var digest) || Digest!=digest ||
                Info.Publisher!="GamePilot" || File.Exists(Path.Combine(DirectoryPath,Signature)))
                throw new InvalidDataException("内置组件与宿主清单不匹配");
            return new(Info,Binary){Proof=new(Digest,"GamePilot",true)};
        }
        var file=new FileInfo(Path.Combine(DirectoryPath,Signature));
        if(!file.Exists || file.Length>4096)throw new InvalidDataException("缺少有效的 plugin.sig");
        var proof=JsonSerializer.Deserialize<Envelope>(File.ReadAllBytes(file.FullName));
        if(proof is not {Format:1,Signature.Length:64,PublicKey.Length:>0})
            throw new InvalidDataException("签名格式无效");
        using var key=ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(proof.PublicKey,out int read);
        if(read!=proof.PublicKey.Length || key.ExportParameters(false).Curve.Oid.Value!=ECCurve.NamedCurves.nistP256.Oid.Value ||
            !key.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(proof.PublicKey) ||
            !key.VerifyData(inventory,proof.Signature,HashAlgorithmName.SHA256))
            throw new InvalidDataException("签名验证失败，包内容或签名已变化");
        var fingerprint=Convert.ToHexString(SHA256.HashData(proof.PublicKey));
        return new(Info,Binary){Proof=new(Digest,fingerprint,false)};
    }

    public static void BeforeLaunch(Plugin plugin)
    {
        if(plugin.Proof is not {} expected)throw new InvalidDataException("尚未验证插件");
        var package=new PluginPackage(Path.GetDirectoryName(plugin.Binary)!);
        var pins=expected.Bundled?new Dictionary<string,string>{{plugin.Info.Id,expected.Digest}}:null;
        if(package.Verify(pins).Proof!=expected || plugin.Binary!=package.Binary)
            throw new InvalidDataException("插件已变更，请重新载入并核对发布者");
    }
}
