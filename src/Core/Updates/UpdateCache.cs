using System.IO.Compression;
using System.Security.Cryptography;

namespace GamePilot.Core;

public sealed record CacheResult(long Bytes, int Packages, int Skipped);

public static class UpdateCache
{
    static bool Plain(string path) => !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
    static IEnumerable<string> Files(string folder)
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(folder))
        {
            if (!Plain(path)) throw new IOException("保留链接目录。");
            if (Directory.Exists(path))
            {
                foreach (var file in Files(path)) yield return file;
            }
            else yield return path;
        }
    }

    // A complete archive is the allowlist for its corresponding extracted staging tree.
    // Leave a modified or partially removed tree alone, including any unknown extra data.
    public static CacheResult Scan(string root, Version installed, bool clean)
    {
        long bytes = 0;
        int count = 0, skipped = 0;
        if (!Directory.Exists(root) || !Plain(root)) return new(0,0,0);
        root = Path.GetFullPath(root);
        foreach (var path in Directory.GetFiles(root,"*.partial"))
        {
            try
            {
                var hash = Path.GetFileNameWithoutExtension(path);
                if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || !Plain(path)) continue;
                long size;
                using (var archive = File.OpenRead(path))
                {
                    size = archive.Length;
                    if (size > 268435456 || !Convert.ToHexString(SHA256.HashData(archive)).Equals(hash,StringComparison.OrdinalIgnoreCase)) continue;
                    archive.Position = 0;
                    using var zip = new ZipArchive(archive,ZipArchiveMode.Read);
                    if (zip.Entries.Count > 5000 || zip.Entries.Sum(e => e.Length) > 536870912) continue;
                    var top = zip.Entries.FirstOrDefault()?.FullName.Replace('\\','/').Split('/')[0];
                    if (top == null || !top.StartsWith("GamePilot-",StringComparison.Ordinal) ||
                        !Version.TryParse(top[10..],out var version) || version > installed ||
                        top != "GamePilot-" + version) continue;
                    var entries = zip.Entries.Where(e => e.Name != "").ToDictionary(
                        e => e.FullName.Replace('\\','/'),StringComparer.OrdinalIgnoreCase);
                    if (!entries.ContainsKey(top+"/GamePilot.exe") || !entries.ContainsKey(top+"/GamePilot.Core.dll")) continue;
                    foreach (var stage in Directory.GetDirectories(root))
                    {
                        if (!Guid.TryParseExact(Path.GetFileName(stage),"N",out _) || !Plain(stage)) continue;
                        var target = Path.Combine(stage,top);
                        if (!Directory.Exists(target) || !Plain(target) ||
                            AppContext.BaseDirectory.StartsWith(target + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) continue;
                        var files = Files(target).ToList();
                        if (files.Count != entries.Count || files.Any(file =>
                        {
                            string name = Path.GetRelativePath(stage,file).Replace('\\','/');
                            if (!entries.TryGetValue(name,out var e) || new FileInfo(file).Length != e.Length) return true;
                            using var disk = File.OpenRead(file);
                            using var source = e.Open();
                            return !SHA256.HashData(disk).SequenceEqual(SHA256.HashData(source));
                        })) { skipped++; continue; }
                        var folders = new HashSet<string>();
                        foreach (var file in files)
                        {
                            var length = new FileInfo(file).Length;
                            if (clean) File.Delete(file);
                            bytes += length;
                            for (var dir = Path.GetDirectoryName(file); dir != null && dir != stage; dir = Path.GetDirectoryName(dir))
                                folders.Add(dir);
                        }
                        if (clean)
                        {
                            foreach (var dir in folders.OrderByDescending(x => x.Length).Append(stage))
                                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
                        }
                    }
                }
                if (clean) File.Delete(path);
                bytes += size; count++;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            { skipped++; }
        }
        return new(bytes,count,skipped);
    }
}
