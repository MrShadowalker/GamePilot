using GamePilot.Sdk;
using System.Text.Json;
using NpgsqlTypes;

namespace GamePilot.Server;

internal sealed partial class AccountAccess
{
    void MapPreferences(WebApplication app)
    {
        const string route="/api/me/plugins/{plugin}/preferences";
        app.MapGet(route,async (HttpContext c,string plugin)=>{
            if(PlayerId(c) is not Guid id)return Results.StatusCode(403);
            if(!PluginPreferences.ValidPlugin(plugin))return Results.BadRequest();
            await using var cmd=db.CreateCommand("""
                SELECT revision,alias,settings FROM gp_identity.plugin_preferences WHERE subject=$1 AND plugin=$2
                """);
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(plugin);
            await using var row=await cmd.ExecuteReaderAsync(c.RequestAborted);
            if(!await row.ReadAsync(c.RequestAborted))return Results.Ok(new PluginPreferences(0,Guid.Empty,new()));
            return Results.Ok(new PluginPreferences(row.GetInt64(0),row.GetGuid(1),
                JsonSerializer.Deserialize<Dictionary<string,string>>(row.GetString(2))!));
        });
        app.MapPost(route,async (HttpContext c,string plugin,PluginPreferences draft)=>{
            if(PlayerId(c) is not Guid id)return Results.StatusCode(403);
            if(!PluginPreferences.ValidPlugin(plugin)||!draft.Valid())return Results.BadRequest();
            const string insert="""
                INSERT INTO gp_identity.plugin_preferences(subject,plugin,settings,revision)
                SELECT $1,$2,$3,1 WHERE (SELECT count(*) FROM gp_identity.plugin_preferences WHERE subject=$1)<128
                ON CONFLICT DO NOTHING RETURNING alias
                """;
            const string update="""
                UPDATE gp_identity.plugin_preferences SET settings=$3,revision=revision+1
                WHERE subject=$1 AND plugin=$2 AND revision=$4 RETURNING alias
                """;
            await using var cmd=db.CreateCommand(draft.Revision==0?insert:update);
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(plugin);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Jsonb,JsonSerializer.Serialize(draft.Values));
            if(draft.Revision>0)cmd.Parameters.AddWithValue(draft.Revision);
            if(await cmd.ExecuteScalarAsync(c.RequestAborted) is not Guid alias)return Results.Conflict();
            return Results.Ok(draft with{Revision=draft.Revision+1,Alias=alias});
        });
    }
}
