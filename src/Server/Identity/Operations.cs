using Npgsql;

namespace GamePilot.Server;

internal sealed partial class AccountAccess
{
    internal sealed record Change(string Name,long Generation,string Action);

    static void MapOperations(WebApplication app,NpgsqlDataSource data)
    {
        var group=app.MapGroup("/api/admin");
        group.AddEndpointFilter(async (context,next)=>
            context.HttpContext.Items["account"] is Principal {Kind:"admin"} ? await next(context) : Results.StatusCode(403));
        group.MapGet("/players",async (string? search,string? state,int? page,CancellationToken token)=>{
            if(search?.Length>32 || page is <0 or >100000 || state is not (null or "all" or "enabled" or "disabled"))
                return Results.BadRequest();
            await using var cmd=data.CreateCommand("""
                WITH players AS (
                  SELECT name,enabled,generation,password_hash='' AS locked
                  FROM gp_identity.accounts WHERE kind='player'
                ), filtered AS (
                  SELECT * FROM players WHERE strpos(name,$1)>0 AND ($2='all' OR enabled=($2='enabled'))
                ), batch AS (
                  SELECT * FROM filtered ORDER BY name LIMIT 15 OFFSET $3
                )
                SELECT jsonb_build_object(
                  'total',(SELECT count(*) FROM players),
                  'enabled',(SELECT count(*) FROM players WHERE enabled),
                  'matches',(SELECT count(*) FROM filtered),
                  'rows',coalesce((SELECT jsonb_agg(to_jsonb(b) || jsonb_build_object('devices',
                    (SELECT count(*) FROM gp_identity.devices WHERE account=b.name AND revoked IS NULL AND expires>now()))
                    ORDER BY b.name) FROM batch b),'[]'::jsonb),
                  'audit',coalesce((SELECT jsonb_agg(to_jsonb(a) ORDER BY seq DESC)
                    FROM (SELECT * FROM gp_identity.operations ORDER BY seq DESC LIMIT 12) a),'[]'::jsonb)
                )::text
                """);
            cmd.Parameters.AddWithValue(search?.Trim().ToLowerInvariant()??"");
            cmd.Parameters.AddWithValue(state??"all");
            cmd.Parameters.AddWithValue((page??0)*15);
            return Results.Text((string)(await cmd.ExecuteScalarAsync(token))!,"application/json");
        });
        group.MapPost("/players",async (Change input,HttpContext c)=>{
            if(input.Name==null || !Accounts.Valid(input.Name) || input.Generation<1 ||
               input.Action is not ("disable" or "enable" or "revoke")) return Results.BadRequest();
            var actor=(Principal)c.Items["account"]!;
            await using var cmd=data.CreateCommand("SELECT gp_identity.manage_player($1,$2,$3,$4,$5)");
            cmd.Parameters.AddWithValue(actor.Name);
            cmd.Parameters.AddWithValue(actor.Generation);
            cmd.Parameters.AddWithValue(input.Name);
            cmd.Parameters.AddWithValue(input.Generation);
            cmd.Parameters.AddWithValue(input.Action);
            return await cmd.ExecuteScalarAsync(c.RequestAborted) is true ? Results.NoContent() : Results.Conflict();
        });
    }
}
