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

using var certificate=new System.Security.Cryptography.X509Certificates.X509Certificate2(
    DatabaseTools.Env("GP_TLS_PFX")??throw new InvalidOperationException("GP_TLS_PFX required"),
    DatabaseTools.Env("GP_TLS_PASSWORD")??throw new InvalidOperationException("GP_TLS_PASSWORD required"),
    System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.DefaultKeySet);
if(!certificate.HasPrivateKey || DateTime.Now<certificate.NotBefore || DateTime.Now>=certificate.NotAfter)
    throw new InvalidOperationException("Invalid server certificate");
var builder=WebApplication.CreateBuilder(new WebApplicationOptions { Args=[] });
builder.Configuration.Sources.Clear();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k=>{
    k.Limits.MaxRequestBodySize=8192;
    k.Listen(System.Net.IPAddress.Loopback,5187,o=>o.UseHttps(certificate));
});
builder.Services.ConfigureHttpJsonOptions(o=>{
    o.SerializerOptions.UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow;
    o.SerializerOptions.NumberHandling=JsonNumberHandling.Strict;
    o.SerializerOptions.PropertyNameCaseInsensitive=false;
});
var app=builder.Build();
DateOnly Today()=>DateOnly.FromDateTime(DateTime.UtcNow);
var provider=DatabaseTools.Env("GP_STORAGE") ?? "sqlite";
LocalAccess? legacy=null;
AccountAccess? access=null;
IUsageRepository data;
try
{
    if(provider=="postgres")
    {
        var db=NpgsqlDataSource.Create(DatabaseTools.Config().ConnectionString);
        app.Lifetime.ApplicationStopped.Register(db.Dispose);
        await AccessPolicy.RequireAsync(db,"gp_runtime");
        await Schema.CheckAsync(db);
        await Accounts.CheckTimelineAsync(db);
        access=new AccountAccess(db);
        app.Lifetime.ApplicationStopped.Register(access.Dispose);
        access.Map(app);
        data=new PostgresRepository(db);
    }
    else if(provider=="sqlite")
    {
        legacy=new LocalAccess();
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
    Console.Error.WriteLine($"Storage startup failed ({e.GetType().Name}). Verify GP_STORAGE, credentials and database role and run migrate for PostgreSQL.");
    Environment.ExitCode=1;
    return;
}
app.Use(async (context,next)=>{
    var request=context.Request;
    if(request.Host.Value!="127.0.0.1:5187" ||
        (request.Headers.TryGetValue("Origin",out var origin) && origin!="https://127.0.0.1:5187"))
    {
        context.Response.StatusCode=403;
        return;
    }
    context.Response.Headers.CacheControl="no-store";
    context.Response.Headers.ContentSecurityPolicy="default-src 'self'; img-src 'self' data:; frame-ancestors 'none'; style-src 'self' 'unsafe-inline'; object-src 'none'; base-uri 'none'";
    context.Response.Headers.XContentTypeOptions="nosniff";
    try
    {
        if(access!=null ? await access.AllowAsync(context) : legacy!.Allow(context)) await next();
    }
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
Console.WriteLine("GamePilot Console  https://127.0.0.1:5187/  (local only)");
if(args.SequenceEqual(new[]{"--test-host"}))
{
    await app.StartAsync();
    await Task.Run(()=>Console.ReadLine());
    await app.StopAsync();
}
else app.Run();
