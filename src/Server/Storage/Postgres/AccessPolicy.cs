using Npgsql;

namespace GamePilot.Server;

internal static class AccessPolicy
{
    public static async Task RequireAsync(NpgsqlDataSource db,string role)
    {
        if(role=="gp_owner")
        {
            await using var owner=db.CreateCommand("""
                SELECT current_user='gp_owner' AND datdba=r.oid AND NOT
                    (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)
                    AND NOT EXISTS(SELECT FROM pg_auth_members WHERE member=r.oid)
                FROM pg_database,pg_roles r WHERE datname=current_database() AND rolname=current_user
                """);
            if(await owner.ExecuteScalarAsync() is not true) throw new InvalidOperationException("Expected dedicated owner");
            return;
        }
        await using var cmd=db.CreateCommand("""
            SELECT current_user=$1 AND NOT (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)
              AND NOT EXISTS(SELECT FROM pg_auth_members WHERE member=r.oid)
              AND NOT (
                has_database_privilege(current_database(),'CREATE,TEMP') OR
                has_schema_privilege(to_regnamespace('gamepilot')::oid,'CREATE') OR
                has_table_privilege('gamepilot.snapshots','DELETE,TRUNCATE,TRIGGER') OR
                has_any_column_privilege('gamepilot.migrations','INSERT,UPDATE') OR
                has_table_privilege('gamepilot.migrations','DELETE,TRUNCATE') OR
                ($1='gp_backup' AND has_any_column_privilege('gamepilot.snapshots','INSERT,UPDATE')))
            FROM pg_roles r WHERE rolname=current_user
            """);
        cmd.Parameters.AddWithValue(role);
        if(await cmd.ExecuteScalarAsync() is not true) throw new InvalidOperationException("Unexpected database role");
    }

    public static async Task GrantAsync(NpgsqlDataSource db)
    {
        await using var con=await db.OpenConnectionAsync();
        await using var tx=await con.BeginTransactionAsync();
        string sql=string.Join("\n",new[]{"Access.sql","Identity.sql","Operations.sql","WebIdentity.sql","Delivery.sql","Profiles.sql","PluginPreferences.sql"}.Select(Schema.Sql))
            .Replace("left(pg_walfile_name(pg_current_wal_lsn()),8)",Deployment.TimelineSql);
        if(!Deployment.Cloud)sql+="\n"+Schema.Sql("Market.sql")+"\n"+Schema.Sql("MarketTrust.sql");
        // Managed backups are controlled by RDS. Never provision a replication or dump role there.
        if(Deployment.Cloud) sql=sql.Replace(",gp_backup","");
        await using var cmd=new NpgsqlCommand(sql,con,tx);
        await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
    }
}
