using NpgsqlTypes;
using GamePilot.Core.Activity;

namespace GamePilot.Server;

internal sealed partial class AccountAccess
{
    static Guid? PlayerId(HttpContext c)=>c.Items["account"] is Principal {Kind:"player"}
        ? c.Items["subject"] as Guid? : null;

    void MapProfiles(WebApplication app)
    {
        app.MapGet("/api/me/profile",async (HttpContext c)=>{
            if(PlayerId(c) is not Guid id)return Results.StatusCode(403);
            await using var cmd=db.CreateCommand("""
                SELECT revision,nickname,avatar,driver_name,goal FROM gp_identity.profiles WHERE subject=$1
                """);
            cmd.Parameters.AddWithValue(id);
            await using var row=await cmd.ExecuteReaderAsync(c.RequestAborted);
            if(!await row.ReadAsync(c.RequestAborted))return Results.Ok(new PlayerProfile(0,"",null,null,null));
            return Results.Ok(new PlayerProfile(row.GetInt64(0),row.GetString(1),
                row.IsDBNull(2)?null:row.GetFieldValue<byte[]>(2),row.IsDBNull(3)?null:row.GetString(3),
                row.IsDBNull(4)?null:row.GetString(4)));
        });
        app.MapPost("/api/me/profile",async (HttpContext c,PlayerProfile profile)=>{
            if(PlayerId(c) is not Guid id)return Results.StatusCode(403);
            if(!profile.Valid())return Results.BadRequest();
            const string create="""
                INSERT INTO gp_identity.profiles(subject,revision,nickname,avatar,driver_name,goal)
                VALUES ($1,1,$2,$3,$4,$5) ON CONFLICT DO NOTHING
                """;
            const string update="""
                UPDATE gp_identity.profiles SET revision=revision+1,nickname=$2,avatar=$3,driver_name=$4,goal=$5
                WHERE subject=$1 AND revision=$6
                """;
            await using var cmd=db.CreateCommand(profile.Revision==0?create:update);
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(profile.Nickname);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Bytea,(object?)profile.Avatar??DBNull.Value);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Text,(object?)profile.DriverName??DBNull.Value);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Text,(object?)profile.Goal??DBNull.Value);
            if(profile.Revision!=0)cmd.Parameters.AddWithValue(profile.Revision);
            if(await cmd.ExecuteNonQueryAsync(c.RequestAborted)!=1)return Results.Conflict();
            return Results.Ok(profile with{Revision=profile.Revision+1});
        });
    }
}
