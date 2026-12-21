using Npgsql;
using System.Security.Cryptography;
using System.Text;

namespace GamePilot.Server;

internal static class Schema
{
    // Published scripts are immutable. Append new versions to this list.
    static readonly string[] Scripts=["001_snapshots.sql","002_reporting.sql"];
    public static int Version=>Scripts.Length;
    internal static string Sql(string file)
    {
        var assembly=typeof(Schema).Assembly;
        var key=assembly.GetManifestResourceNames().Single(x=>x.EndsWith("."+file,StringComparison.Ordinal));
        using var reader=new StreamReader(assembly.GetManifestResourceStream(key)!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    public static async Task CheckAsync(NpgsqlDataSource db,bool apply=false)
    {
        await using var con=await db.OpenConnectionAsync();
        await using var tx=await con.BeginTransactionAsync();
        async Task Execute(string sql)
        {
            await using var cmd=new NpgsqlCommand(sql,con,tx);
            await cmd.ExecuteNonQueryAsync();
        }
        if(apply)
        {
            await Execute("""
                SELECT pg_advisory_xact_lock(71358401);
                CREATE SCHEMA IF NOT EXISTS gamepilot;
                CREATE TABLE IF NOT EXISTS gamepilot.migrations(
                    id integer PRIMARY KEY, digest text NOT NULL, applied_at timestamptz NOT NULL DEFAULT now());
                """);
        }
        var applied=new Dictionary<int,string>();
        await using(var cmd=new NpgsqlCommand("SELECT id,digest FROM gamepilot.migrations",con,tx))
        await using(var rows=await cmd.ExecuteReaderAsync())
            while(await rows.ReadAsync()) applied.Add(rows.GetInt32(0),rows.GetString(1));
        if(applied.Keys.Any(i=>i<1 || i>applied.Count || i>Version))
            throw new InvalidDataException("Unsupported migration history");
        for(int i=1;i<=Version;i++)
        {
            string sql=Sql(Scripts[i-1]);
            string digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql)));
            if(applied.TryGetValue(i,out var existing))
            {
                if(existing!=digest) throw new InvalidDataException("Migration checksum mismatch");
                continue;
            }
            if(!apply) throw new InvalidDataException("Run migrate before serving");
            await Execute(sql);
            await using var cmd=new NpgsqlCommand("INSERT INTO gamepilot.migrations(id,digest) VALUES ($1,$2)",con,tx);
            cmd.Parameters.AddWithValue(i);
            cmd.Parameters.AddWithValue(digest);
            await cmd.ExecuteNonQueryAsync();
        }
        await Execute("SELECT source,day,installation,revision,version,eligible,attempted,succeeded,failed,payload FROM gamepilot.snapshots LIMIT 0");
        await tx.CommitAsync();
    }
}
