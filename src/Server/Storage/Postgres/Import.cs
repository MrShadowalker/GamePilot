using GamePilot.Core.Analytics;
using Microsoft.Data.Sqlite;
using Npgsql;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GamePilot.Server;

internal static class Import
{
    public static async Task FromSqliteAsync(NpgsqlDataSource db,string path,bool dryRun,DateOnly today)
    {
        if(!OperatingSystem.IsWindows() || !File.Exists(path)) throw new InvalidDataException();
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
        using var input=new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource=Path.GetFullPath(path),Mode=SqliteOpenMode.ReadOnly,Pooling=false
        }.ToString());
        input.Open();
        using var cmd=input.CreateCommand();
        cmd.CommandText="SELECT source,day,installation,revision,payload FROM snapshots ORDER BY source,day,installation";
        using var rows=cmd.ExecuteReader();
        await using var con=await db.OpenConnectionAsync();
        await using var tx=await con.BeginTransactionAsync();
        var json=new JsonSerializerOptions { UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow };
        int saved=0,duplicate=0,stale=0,expired=0;
        while(rows.Read())
        {
            string source=rows.GetString(0);
            var day=DateOnly.FromDayNumber(rows.GetInt32(1));
            if(day<today.AddDays(-29)) { expired++; continue; }
            var upload=JsonSerializer.Deserialize<UsageUpload>(rows.GetString(4),json)
                ?? throw new InvalidDataException();
            if(!Rules.Valid(source,upload,today,importing:true) || day!=upload.Snapshot.Day ||
               upload.Installation.ToString("N")!=rows.GetString(2) || upload.Revision!=rows.GetInt64(3))
                throw new InvalidDataException("Invalid source snapshot");
            switch(await PostgresRepository.MergeAsync(tx,source,upload,default))
            {
                case "saved": saved++; break;
                case "duplicate": duplicate++; break;
                case "stale": stale++; break;
                default: throw new InvalidDataException("Conflicting revision");
            }
        }
        if(dryRun) await tx.RollbackAsync();
        else await tx.CommitAsync();
        Console.WriteLine($"dryRun={dryRun} saved={saved} duplicate={duplicate} stale={stale} expired={expired}");
    }
}
