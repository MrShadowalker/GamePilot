using System.Security.Cryptography;
using System.Text.Json;

namespace GamePilot.Core;

// The launcher links this file directly. Recovery must not depend on a working desktop or SQLite runtime.
public sealed class InstallState(string root, string data)
{
    public static readonly string Programs = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData),"Programs","GamePilot");
    public const string UpgradeGate = @"Local\GamePilot.Install.v1";
    public const string ClientGate = @"Local\GamePilot.Desktop.v01";
    public string Launcher => Path.Combine(root,"start","GamePilot.Start.exe");
    public string Versions => Path.Combine(root,"versions");
    string StateFile => Path.Combine(root,"installation.json");
    string Db => Path.Combine(data,"pilot.sqlite");
    string Backup(string id) => Path.Combine(data,"recovery",Guid.ParseExact(id,"N").ToString("N"));
    public sealed record State(string Active, string? Previous = null, string? Trial = null,
        string? Transaction = null, string? Digest = null);
    public State Read()
    {
        var s = JsonSerializer.Deserialize<State>(File.ReadAllBytes(StateFile)) ?? throw new InvalidDataException();
        if (!Path.IsPathFullyQualified(s.Active) || !Path.GetFileName(s.Active).Equals("GamePilot.exe",StringComparison.OrdinalIgnoreCase)
            || !File.Exists(s.Active)) throw new IOException("找不到上一份可用的 GamePilot。");
        return s;
    }
    static void Durable(string path, Action<FileStream> writer)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,
            65536,FileOptions.WriteThrough))
        {
            writer(stream);
            stream.Flush(true);
        }
        File.Move(temp,path,true);
    }
    void Write(State state) => Durable(StateFile,f => JsonSerializer.Serialize(f,state));
    public void Initialize(string current)
    {
        Directory.CreateDirectory(root);
        if (!File.Exists(StateFile)) Write(new(current));
        var s = Read();
        if (s.Trial != null || !string.Equals(s.Active,current,StringComparison.OrdinalIgnoreCase))
            throw new IOException("请使用固定入口启动当前版本后再更新。");
    }
    public void Begin(string current, string candidate)
    {
        Initialize(current);
        if (!File.Exists(candidate) || !Path.GetFullPath(candidate).StartsWith(Versions + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("缺少待安装版本。");
        string id = Guid.NewGuid().ToString("N");
        string backup = Directory.CreateDirectory(Backup(id)).FullName;
        using var input = File.OpenRead(Db);
        if (new[]{"-journal","-wal","-shm"}.Any(s => File.Exists(Db+s))) throw new IOException("数据库事务尚未结束。");
        var digest = Convert.ToHexString(SHA256.HashData(input));
        input.Position = 0;
        Durable(Path.Combine(backup,"before.sqlite"),f => input.CopyTo(f));
        Write(Read() with { Trial = candidate, Transaction = id, Digest = digest });
    }
    public void Commit(string candidate)
    {
        var s = Read();
        if (!string.Equals(candidate,s.Trial,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("更新目标不匹配。");
        Write(new(candidate,s.Active));
    }
    public bool Recover()
    {
        var state = Read();
        if (state.Trial == null) return false;
        string folder = Backup(state.Transaction!);
        using var original = File.OpenRead(Path.Combine(folder,"before.sqlite"));
        if (Convert.ToHexString(SHA256.HashData(original)) != state.Digest)
            throw new InvalidDataException("恢复副本损坏，已保留当前数据库。");
        original.Position = 0;
        // Preserve the interrupted database and its journals before substituting the snapshot.
        foreach (var suffix in new[]{"","-journal","-wal","-shm"})
            if (File.Exists(Db+suffix))
                File.Move(Db+suffix,Path.Combine(folder,Guid.NewGuid().ToString("N")+".sqlite"+suffix));
        Durable(Db,f => original.CopyTo(f));
        Write(new(state.Active,state.Previous));
        return true;
    }

    public static void CopyTree(string source,string target,bool preserve = false)
    {
        if (File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("不支持链接目录。");
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFileSystemEntries(source))
        {
            var attr = File.GetAttributes(file);
            if (attr.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("不支持链接文件。");
            var dest = Path.Combine(target,Path.GetFileName(file));
            if (attr.HasFlag(FileAttributes.Directory)) CopyTree(file,dest,preserve);
            else if (!preserve || !File.Exists(dest))
            {
                using var input = File.OpenRead(file);
                using var output = new FileStream(dest,FileMode.CreateNew,FileAccess.Write);
                input.CopyTo(output);
                output.Flush(true);
            }
        }
    }
    public string Prepare(string source,string version,string current)
    {
        if (Version.Parse(version).ToString(3) != version) throw new InvalidDataException();
        Initialize(current);
        Directory.CreateDirectory(Versions);
        var dest = Path.Combine(Versions,version);
        if (Directory.Exists(dest)) dest += "-" + Guid.NewGuid().ToString("N");
        var temp = dest + ".building";
        if (Directory.Exists(temp)) temp += "-" + Guid.NewGuid().ToString("N");
        CopyTree(source,temp);
        foreach (var name in new[]{"plugins","catalog"})
        {
            var existing = Path.Combine(Path.GetDirectoryName(current)!,name);
            if (Directory.Exists(existing)) CopyTree(existing,Path.Combine(temp,name),true);
        }
        if (!File.Exists(Launcher))
        {
            var stage = Path.Combine(root,"start-" + Guid.NewGuid().ToString("N"));
            CopyTree(Path.Combine(source,"launcher"),stage);
            Directory.Move(stage,Path.GetDirectoryName(Launcher)!);
        }
        Directory.Move(temp,dest);
        return Path.Combine(dest,"GamePilot.exe");
    }
}
