using GamePilot.Core.Analytics;
using GamePilot.Server;
using System.Text.Json.Serialization;

using Npgsql;

if(args.Length>0 && !args.SequenceEqual(new[]{"--test-host"}))
{
    try { await DatabaseTools.RunAsync(args); }
    catch(Exception e)
    {
        string reason=e is PostgresException pg ? pg.SqlState : e.GetType().Name;
        Console.Error.WriteLine($"Database operation failed ({reason}). Check configuration, schema, input and target. Do not switch databases.");
        Environment.ExitCode=1;
    }
    return;
}

var builder=WebApplication.CreateBuilder(new WebApplicationOptions { Args=[] });
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k=>{
    k.Limits.MaxRequestBodySize=8192;
    k.Listen(System.Net.IPAddress.Loopback,5187);
});
builder.Services.ConfigureHttpJsonOptions(o=>{
    o.SerializerOptions.UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow;
    o.SerializerOptions.NumberHandling=JsonNumberHandling.Strict;
    o.SerializerOptions.PropertyNameCaseInsensitive=false;
});
var app=builder.Build();
DateOnly Today()=>DateOnly.FromDateTime(DateTime.UtcNow);
var provider=DatabaseTools.Env("GP_STORAGE") ?? "sqlite";
LocalAccess access;
IUsageRepository data;
try
{
    access=new LocalAccess();
    if(provider=="postgres")
    {
        var db=NpgsqlDataSource.Create(DatabaseTools.Config().ConnectionString);
        app.Lifetime.ApplicationStopped.Register(db.Dispose);
        await AccessPolicy.RequireAsync(db,"gp_runtime");
        await Schema.CheckAsync(db);
        data=new PostgresRepository(db);
    }
    else if(provider=="sqlite")
    {
        var root=Path.Combine(app.Environment.ContentRootPath,"local");
        Directory.CreateDirectory(root);
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
        data=new LocalRepository(Path.Combine(root,"analytics.sqlite"));
    }
    else throw new InvalidOperationException();
    await data.PruneAsync(Today(),default);
}
catch(Exception e)
{
    Console.Error.WriteLine($"Storage startup failed ({e.GetType().Name}). Verify separate GP_VIEW_KEY and GP_INGEST_KEY, GP_STORAGE and database role and run migrate for PostgreSQL.");
    Environment.ExitCode=1;
    return;
}
app.Use(async (context,next)=>{
    var request=context.Request;
    if(request.Host.Value!="127.0.0.1:5187" ||
        (request.Headers.TryGetValue("Origin",out var origin) && origin!="http://127.0.0.1:5187"))
    {
        context.Response.StatusCode=403;
        return;
    }
    context.Response.Headers.CacheControl="no-store";
    context.Response.Headers.ContentSecurityPolicy="default-src 'self'; img-src 'self' data:; frame-ancestors 'none'; style-src 'self' 'unsafe-inline'; object-src 'none'; base-uri 'none'";
    context.Response.Headers.XContentTypeOptions="nosniff";
    if(!access.Allow(context)) return;
    try { await next(); }
    catch(BadHttpRequestException e) { context.Response.StatusCode=e.StatusCode; }
    catch(Exception) when(!context.Response.HasStarted) { context.Response.StatusCode=503; }
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/api/health",()=>Results.Ok(new { service="GamePilot.Server",schema=1,storage=provider }));
app.MapPost("/api/v1/{source}/days",async (string source,UsageUpload input,HttpRequest request,CancellationToken token)=>{
    var today=Today();
    if(request.Headers["X-GamePilot-Local"]!="1" || !Rules.Valid(source,input,today))
        return Results.BadRequest();
    var result=await data.SaveAsync(source,input,today,token);
    return result=="conflict" ? Results.Conflict() : Results.Ok(new { result });
});
app.MapGet("/api/v1/{source}/overview",async (string source,int days,string? version,CancellationToken token)=>{
    if(source is not ("demo" or "lab") || days is not (7 or 30) ||
       (version!=null && !Rules.VersionValid(version))) return Results.BadRequest();
    var today=Today();
    return Results.Ok(await data.OverviewAsync(source,today,days,version,token));
});
Console.WriteLine("GamePilot Console  http://127.0.0.1:5187/  (local only)");
if(args.SequenceEqual(new[]{"--test-host"}))
{
    await app.StartAsync();
    await Task.Run(()=>Console.ReadLine());
    await app.StopAsync();
}
else app.Run();
