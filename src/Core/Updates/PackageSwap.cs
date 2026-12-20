namespace GamePilot.Core;

// Called from the staged copy after the installed client has exited.
// Only touch files supplied by this release. Keep unbundled extensions in place.
public static class PackageSwap
{
    public static void Apply(string source, string target, Func<bool> launch)
    {
        var previous = new Stack<(string path,string? backup)>();
        var rollback = Path.Combine(Path.GetDirectoryName(source)!, "previous");
        Directory.CreateDirectory(rollback);
        try
        {
            foreach (var file in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(source,file);
                var path = Path.Combine(target,relative);
                for (var parent = new DirectoryInfo(Path.GetDirectoryName(path)!); parent != null; parent = parent.Parent)
                    if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        throw new IOException("更新路径包含链接。");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                string? old = null;
                if (File.Exists(path))
                {
                    old = Path.Combine(rollback,relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(old)!);
                    File.Copy(path,old);
                }
                try { File.Copy(file,temp); File.Move(temp,path,true); }
                finally { if (File.Exists(temp)) File.Delete(temp); }
                previous.Push((path,old));
            }
            if (!launch()) throw new IOException("新版启动失败。");
        }
        catch
        {
            foreach (var (path,old) in previous)
                if (old == null) File.Delete(path); else File.Copy(old,path,true);
            throw;
        }
    }
}
