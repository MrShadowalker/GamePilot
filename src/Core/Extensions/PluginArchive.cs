using System.IO.Compression;
using System.Text.RegularExpressions;

namespace GamePilot.Core;

// v1 is a single signed plugin tree. No install scripts or archive-controlled destination.
public static class PluginArchive
{
    const string Prefix="GamePilot.Plugin.v1/";
    const long Limit=256L*1024*1024;
    static string Name(string path)
    {
        var segments=path.Split('/');
        if(path.Length>240 || segments.Length>11 || segments.Any(s=>s.Length==0 || s.EndsWith('.') ||
            s.EndsWith(' ') || s.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || s.Contains('\\') ||
            Regex.IsMatch(s,@"^(CON|NUL|PRN|AUX|COM[1-9]|LPT[1-9])(\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)))
            throw new InvalidDataException("安装包内文件名无效");
        return path;
    }

    public static void Pack(string source,string output)
    {
        var package=new PluginPackage(source);
        var proof=package.Verify().Proof!;
        output=Path.GetFullPath(output);
        if(!output.EndsWith(".gppkg",StringComparison.OrdinalIgnoreCase) ||
            output.StartsWith(package.DirectoryPath+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请将 .gppkg 输出到插件目录外");
        var temp=output+"."+Guid.NewGuid().ToString("N");
        try
        {
            using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create))
            {
                foreach(var file in Directory.EnumerateFiles(package.DirectoryPath,"*",SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                {
                    var relative=Name(Path.GetRelativePath(package.DirectoryPath,file).Replace('\\','/'));
                    zip.CreateEntryFromFile(file,Prefix+relative,CompressionLevel.Optimal);
                }
            }
            using var staged=Stage(temp,Path.GetDirectoryName(output)!,true);
            if(staged.Plugin.Proof!=proof)throw new InvalidDataException("打包期间内容已变化");
            File.Move(temp,output);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    public static StagedPlugin Stage(string file,string scratch)=>Stage(file,scratch,false);

    static StagedPlugin Stage(string file,string scratch,bool temporary)
    {
        if(!temporary && !file.EndsWith(".gppkg",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("只接受 .gppkg 文件");
        using var input=File.OpenRead(file);
        if(input.Length>Limit+1024*1024)throw new InvalidDataException("压缩包过大");
        using var zip=new ZipArchive(input,ZipArchiveMode.Read);
        if(zip.Entries.Count is <3 or >1024)throw new InvalidDataException("安装包文件数无效");
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long size=0;
        var root=Directory.CreateDirectory(Path.GetFullPath(scratch));
        if(root.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("暂存目录不能为链接");
        var dest=Path.Combine(root.FullName,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dest);
        try
        {
            var buffer=new byte[81920];
            foreach(var entry in zip.Entries)
            {
                if(!entry.FullName.StartsWith(Prefix,StringComparison.Ordinal) ||
                    (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint)!=0 ||
                    ((entry.ExternalAttributes>>16)&0xf000) is not (0 or 0x8000))
                    throw new InvalidDataException("不支持的包格式或文件类型");
                var relative=Name(entry.FullName[Prefix.Length..]);
                var target=Path.GetFullPath(Path.Combine(dest,relative));
                if(!target.StartsWith(dest+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) ||
                    !paths.Add(target) || entry.Length>Limit-size)throw new InvalidDataException("路径重复或内容过大");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var read=entry.Open();
                using var write=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                int count;
                while((count=read.Read(buffer))>0)
                {
                    if((size+=count)>Limit)throw new InvalidDataException("解压内容过大");
                    write.Write(buffer,0,count);
                }
                if(write.Length!=entry.Length)throw new InvalidDataException("文件长度不符");
                write.Flush(true);
            }
            return new(root.FullName,dest,new PluginPackage(dest).Verify(),size);
        }
        catch{StagedPlugin.Clean(root.FullName,dest);throw;}
    }
}

public sealed class StagedPlugin : IDisposable
{
    readonly string root;
    internal string DirectoryPath {get;}
    public Plugin Plugin {get;}
    public long Size {get;}
    internal StagedPlugin(string root,string path,Plugin plugin,long size)
        =>(this.root,DirectoryPath,Plugin,Size)=(root,path,plugin,size);
    internal static void Clean(string parent,string path)
    {
        if(!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent)),StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(Path.GetFileName(path),"N",out _))
            throw new InvalidDataException("暂存路径无效");
        if(Directory.Exists(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            Directory.Delete(path,true);
    }
    public void Dispose()=>Clean(root,DirectoryPath);
}
