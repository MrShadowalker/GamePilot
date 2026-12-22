using Npgsql;
using System.Text.RegularExpressions;

namespace GamePilot.Server;

internal static class DatabaseTools
{
    public static string? Env(string name)=>Environment.GetEnvironmentVariable(name);
    static string Required(string key)=>Env(key) is {Length:>0} value?value:throw new InvalidOperationException();

    public static NpgsqlConnectionStringBuilder Config()
    {
        string database=Required("GP_PG_DATABASE"),user=Required("GP_PG_USER");
        if(!Regex.IsMatch(database,@"\Agp_[a-z0-9_]{1,60}\z") ||
           !Regex.IsMatch(user,@"\A[a-z_][a-z0-9_]{0,62}\z") ||
           !int.TryParse(Required("GP_PG_PORT"),out int port) || port is <1 or >65535)
            throw new InvalidDataException();
        var cfg=new NpgsqlConnectionStringBuilder {
            Host="127.0.0.1",Port=port,Database=database,Username=user,Password=Required("GP_PG_PASSWORD"),
            MaxPoolSize=12,Timeout=5,CommandTimeout=60,ApplicationName="GamePilot.Local"
        };
        Deployment.Configure(cfg);
        return cfg;
    }

    public static async Task RunAsync(string[] args)
    {
        if(!Deployment.Cloud && args is ["catalog-keygen",var keyPath]){CatalogSigner.Generate(keyPath);return;}
        if(Deployment.Cloud && args[0] is not ("account" or "migrate"))
            throw new InvalidOperationException("Local maintenance command only");
        var config=Config();
        await using var db=NpgsqlDataSource.Create(config.ConnectionString);
        await AccessPolicy.RequireAsync(db,args[0] is "backup" or "schedule" ? "gp_backup":"gp_owner");
        switch(args)
        {
            case ["account", ..]:
                await Accounts.ManageAsync(db,args);
                break;
            case ["schedule", ..]:
                await BackupSchedule.RunAsync(db,config,args);
                break;
            case ["migrate"]:
                await Schema.CheckAsync(db,true);
                await AccessPolicy.GrantAsync(db);
                Console.WriteLine($"Schema v{Schema.Version} ready");
                break;
            case ["restore",var archive]:
                await Archives.RestoreAsync(db,config,archive);
                await AccessPolicy.GrantAsync(db);
                break;
            case ["backup",var path]:
                await Schema.CheckAsync(db);
                await Archives.BackupAsync(db,config,path);
                break;
            case ["import-sqlite",var file,var mode] when mode is "--apply" or "--dry-run":
                await Schema.CheckAsync(db);
                await Import.FromSqliteAsync(db,file,mode=="--dry-run",DateOnly.FromDateTime(DateTime.UtcNow));
                break;
            default: throw new ArgumentException("Unknown database operation");
        }
    }
}
