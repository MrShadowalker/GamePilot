using Microsoft.AspNetCore.Identity;
using Npgsql;
using System.Text.RegularExpressions;

namespace GamePilot.Server;

internal static class Accounts
{
    public static readonly PasswordHasher<string> Hasher=new();
    public static bool Valid(string value)=>Regex.IsMatch(value,@"\A[a-z][a-z0-9_-]{2,31}\z");

    public static async Task CheckTimelineAsync(NpgsqlDataSource db)
    {
        await using var cmd=db.CreateCommand($"""
            SELECT timeline={Deployment.TimelineSql} FROM gp_identity.binding
            """);
        if(await cmd.ExecuteScalarAsync() is not true)
            throw new InvalidOperationException("Identity review required after physical recovery");
    }

    static async Task QuarantineAsync(NpgsqlDataSource db)
    {
        await using var con=await db.OpenConnectionAsync();
        await using var tx=await con.BeginTransactionAsync();
        await using var cmd=new NpgsqlCommand($"""
            UPDATE gp_identity.binding SET timeline={Deployment.TimelineSql}
            WHERE timeline<>{Deployment.TimelineSql}
            """,con,tx);
        if(await cmd.ExecuteNonQueryAsync()!=1) throw new InvalidOperationException("Not a restored timeline");
        cmd.CommandText="""
            DELETE FROM gp_identity.sessions;
            DELETE FROM gp_identity.challenges;
            DELETE FROM gp_identity.wechat;
            DELETE FROM gp_identity.outbox;
            UPDATE gp_identity.accounts SET enabled=false,password_hash='',generation=generation+1;
            UPDATE gp_identity.devices SET revoked=now() WHERE revoked IS NULL;
            """;
        await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        Console.WriteLine("Recovered identities disabled. Reset passwords before enabling accounts.");
    }

    public static async Task ManageAsync(NpgsqlDataSource db,string[] args)
    {
        if(args is ["account","quarantine-recovery"])
        {
            await QuarantineAsync(db);
            return;
        }
        await CheckTimelineAsync(db);
        if(args.Length<3 || !Valid(args[2])) throw new ArgumentException();
        string user=args[2];
        string sql=args switch {
            ["account","create",_,"viewer" or "player" or "admin"] =>
                "INSERT INTO gp_identity.accounts(name,password_hash,kind) VALUES ($1,$2,$3)",
            ["account","reset",_] =>
                "UPDATE gp_identity.accounts SET password_hash=$2,generation=generation+1 WHERE name=$1",
            ["account","disable",_] =>
                "UPDATE gp_identity.accounts SET enabled=false,generation=generation+1 WHERE name=$1",
            ["account","enable",_] =>
                "UPDATE gp_identity.accounts SET enabled=true WHERE name=$1 AND password_hash<>''",
            _=>throw new ArgumentException()
        };
        await using var con=await db.OpenConnectionAsync();
        await using var tx=await con.BeginTransactionAsync();
        await using var cmd=new NpgsqlCommand(sql,con,tx);
        cmd.Parameters.AddWithValue(user);
        if(args[1] is "create" or "reset")
        {
            if(!Console.IsInputRedirected) throw new InvalidOperationException("Supply password on stdin");
            var password=Console.ReadLine();
            if(password is not { Length:>=16 and <=128 } || password.Any(c=>c<'!' || c>'~'))
                throw new ArgumentException();
            cmd.Parameters.AddWithValue(Hasher.HashPassword(user,password));
            if(args[1]=="create") cmd.Parameters.AddWithValue(args[3]);
        }
        if(await cmd.ExecuteNonQueryAsync()!=1) throw new InvalidOperationException();
        if(args[1] is "disable" or "reset")
        {
            cmd.Parameters.Clear();
            cmd.CommandText="UPDATE gp_identity.devices SET revoked=now() WHERE account=$1 AND revoked IS NULL";
            cmd.Parameters.AddWithValue(user);
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        Console.WriteLine("Account updated");
    }
}
