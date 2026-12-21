using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace GamePilot.Server;

internal static class Archives
{
    sealed record Manifest(int Format,int Schema,string Sha256,long Rows,string Contents);

    static async Task ToolAsync(NpgsqlConnectionStringBuilder cfg,string tool,params string[] args)
    {
        var bin=DatabaseTools.Env("GP_PG_BIN");
        if(!Path.IsPathFullyQualified(bin??"")) throw new InvalidDataException();
        var spec=new ProcessStartInfo(Path.Combine(bin!,tool+(OperatingSystem.IsWindows()?".exe":""))) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true
        };
        foreach(string key in spec.Environment.Keys.Where(x=>x.StartsWith("PG",StringComparison.OrdinalIgnoreCase)
            || x.StartsWith("GP_",StringComparison.OrdinalIgnoreCase)).ToArray()) spec.Environment.Remove(key);
        spec.Environment["PGPASSWORD"]=cfg.Password;
        foreach(string arg in new[]{"--no-password","--host=127.0.0.1","--port="+cfg.Port,
            "--username="+cfg.Username,"--dbname="+cfg.Database}.Concat(args)) spec.ArgumentList.Add(arg);
        using var process=Process.Start(spec)??throw new InvalidOperationException();
        await process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        await process.WaitForExitAsync();
        if(process.ExitCode!=0) throw new InvalidOperationException();
    }

    static async Task<string> DigestAsync(string path)
    {
        await using var file=File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file));
    }

    static async Task<(long Rows,string Hash)> FingerprintAsync(NpgsqlTransaction tx)
    {
        await using var cmd=new NpgsqlCommand("""
            SELECT to_jsonb(s)::text FROM gamepilot.snapshots s
            ORDER BY source COLLATE "C",day,installation
            """,tx.Connection,tx);
        long count=0;
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var reader=await cmd.ExecuteReaderAsync();
        while(await reader.ReadAsync())
        {
            hash.AppendData(Encoding.UTF8.GetBytes(reader.GetString(0)+"\n"));
            count++;
        }
        return (count,Convert.ToHexString(hash.GetHashAndReset()));
    }

    public static async Task BackupAsync(NpgsqlDataSource db,NpgsqlConnectionStringBuilder cfg,string path)
    {
        path=Path.GetFullPath(path);
        if(!path.EndsWith(".dump",StringComparison.OrdinalIgnoreCase) ||
            File.Exists(path) || File.Exists(path+".json")) throw new InvalidDataException();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".partial";
        try
        {
            await using var con=await db.OpenConnectionAsync();
            await using var tx=await con.BeginTransactionAsync(IsolationLevel.RepeatableRead);
            await using var export=new NpgsqlCommand("SELECT pg_export_snapshot()",con,tx);
            string snapshot=(string)(await export.ExecuteScalarAsync())!;
            await ToolAsync(cfg,"pg_dump","--format=custom","--schema=gamepilot","--no-acl",
                "--snapshot="+snapshot,"--file="+temp);
            var (rows,hash)=await FingerprintAsync(tx);
            await tx.CommitAsync();
            var manifest=new Manifest(1,Schema.Version,await DigestAsync(temp),rows,hash);
            await File.WriteAllTextAsync(temp+".json",JsonSerializer.Serialize(manifest));
            File.Move(temp,path);
            File.Move(temp+".json",path+".json");
            Console.WriteLine($"Backup complete rows={rows}");
        }
        finally { File.Delete(temp); File.Delete(temp+".json"); }
    }

    internal static async Task RotateAsync(string folder,string newest,int keep)
    {
        var valid=new List<string>();
        foreach(string path in Directory.EnumerateFiles(folder,"auto-*.dump").OrderDescending(StringComparer.Ordinal))
        {
            if(!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path),@"^auto-[0-9]{8}T[0-9]{13}Z\.dump$") ||
               !File.Exists(path+".json") || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) ||
               File.GetAttributes(path+".json").HasFlag(FileAttributes.ReparsePoint)) continue;
            try
            {
                var m=JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(path+".json"));
                if(m is { Format:1 } && m.Schema==Schema.Version && m.Sha256==await DigestAsync(path)) valid.Add(path);
            }
            catch(JsonException) { /* Preserve damaged metadata for inspection. */ }
        }
        if(valid.FirstOrDefault()!=newest) throw new InvalidDataException("Verify newest archive before pruning");
        foreach(string path in valid.Skip(keep))
        {
            File.Delete(path);
            File.Delete(path+".json");
        }
    }

    public static async Task RestoreAsync(NpgsqlDataSource db,NpgsqlConnectionStringBuilder cfg,string path)
    {
        path=Path.GetFullPath(path);
        var meta=JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(path+".json"));
        if(meta is not { Format:1 } || meta.Schema!=Schema.Version || await DigestAsync(path)!=meta.Sha256)
            throw new InvalidDataException("Invalid archive");
        await using var check=db.CreateCommand("""
            SELECT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname !~ '^pg_' AND nspname NOT IN ('public','information_schema'))
                OR EXISTS(SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                          WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema')
            """);
        if((bool)(await check.ExecuteScalarAsync())!) throw new InvalidOperationException("Target not empty");
        await ToolAsync(cfg,"pg_restore","--no-owner","--no-acl","--exit-on-error","--single-transaction",path);
        await Schema.CheckAsync(db);
        await using var con=await db.OpenConnectionAsync();
        await using var tx=await con.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        var fingerprint=await FingerprintAsync(tx);
        if(fingerprint!=(meta.Rows,meta.Contents)) throw new InvalidDataException("Restored data mismatch");
        Console.WriteLine($"Restore verified rows={meta.Rows}");
    }
}
