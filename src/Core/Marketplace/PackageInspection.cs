namespace GamePilot.Core.Marketplace;

public record PackageInspection(int Files,long ExpandedSize,string Compatibility,string[] Findings)
{
    public bool Passed=>Findings.Length==0;
    public static PackageInspection Inspect(StagedPlugin stage)
    {
        var files=Directory.GetFiles(stage.DirectoryPath,"*",SearchOption.AllDirectories);
        List<string> issues=[];
        foreach(var file in files)
        {
            var ext=Path.GetExtension(file).ToLowerInvariant();
            if(ext is ".cmd" or ".ps1" or ".bat" or ".vbs" or ".js" or ".lnk" or ".msi" or ".hta" or ".scr")
                issues.Add("包含未支持的脚本或安装文件");
            if(ext==".exe"&&file!=stage.Plugin.Binary)issues.Add("包含其他可执行入口");
        }
        using var reader=new BinaryReader(File.OpenRead(stage.Plugin.Binary));
        bool Header()
        {
            if(reader.BaseStream.Length<64||reader.ReadUInt16()!=0x5a4d)return false;
            reader.BaseStream.Position=60;
            int offset=reader.ReadInt32();
            if(offset<64||offset>reader.BaseStream.Length-24)return false;
            reader.BaseStream.Position=offset;
            return reader.ReadUInt32()==0x4550&&reader.ReadUInt16() is 0x8664 or 0x014c;
        }
        if(!Header())issues.Add("入口不是支持的 Windows x64 或 x86 程序");
        var m=stage.Plugin.Info;
        return new(files.Length,stage.Size,$"宿主 {ReleaseFeed.Current} · API {m.Api} · {m.Scope} · 版本与权限声明通过",issues.Distinct().ToArray());
    }
}
