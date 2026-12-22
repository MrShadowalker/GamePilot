using GamePilot.Core.Analytics;
using GamePilot.Server;
using System.Text.Json.Serialization;

using Npgsql;

bool preflight=args is ["preflight"];
if(!preflight && args.Length>0 && !args.SequenceEqual(new[]{"--test-host"}))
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

System.Security.Cryptography.X509Certificates.X509Certificate2 LoadCertificate()
{
    var cert=new System.Security.Cryptography.X509Certificates.X509Certificate2(
    DatabaseTools.Env("GP_TLS_PFX")??throw new InvalidOperationException("GP_TLS_PFX required"),
    DatabaseTools.Env("GP_TLS_PASSWORD")??throw new InvalidOperationException("GP_TLS_PASSWORD required"),
    System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.DefaultKeySet);
    if(!cert.HasPrivateKey || DateTime.Now<cert.NotBefore || DateTime.Now>=cert.NotAfter)
        throw new InvalidOperationException("Invalid server certificate");
    Deployment.CheckRuntime(cert);
    return cert;
}
System.Security.Cryptography.X509Certificates.X509Certificate2 certificate;
try{certificate=LoadCertificate();}
catch(Exception e){
    Console.Error.WriteLine($"Invalid TLS or deployment configuration ({e.GetType().Name}).");
    Environment.ExitCode=1;
    return;
}
using var certificateLifetime=certificate;
var origin=Deployment.Origin;
if(preflight)
{
    Console.WriteLine(Deployment.Cloud?"PASS aliyun runtime preflight (offline, VerifyFull, STARTTLS)":"PASS local TLS configuration");
    return;
}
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
builder.Services.AddSingleton<MailDelivery>();
builder.Services.AddHostedService(sp=>sp.GetRequiredService<MailDelivery>());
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
        app.Services.GetRequiredService<MailDelivery>().Attach(db,certificate);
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
    if("https://"+request.Host.Value!=origin ||
        (request.Headers.TryGetValue("Origin",out var sourceOrigin) && sourceOrigin!=origin))
    {
        context.Response.StatusCode=403;
        return;
    }
    context.Response.Headers["Referrer-Policy"]="no-referrer";
    context.Response.Headers.CacheControl="no-store";
    context.Response.Headers.ContentSecurityPolicy="default-src 'self'; img-src 'self' data:; frame-ancestors 'none'; style-src 'self' 'unsafe-inline'; object-src 'none'; base-uri 'none'";
    context.Response.Headers.XContentTypeOptions="nosniff";
    try
    {
        if(access!=null ? await access.AllowAsync(context) : legacy!.Allow(context)) await next();
    }
    catch(BadHttpRequestException e) { context.Response.StatusCode=e.StatusCode; }
    catch(Exception e) when(!context.Response.HasStarted)
    {
        if(args is ["--test-host"])Console.Error.WriteLine($"Test request failed: {e.GetType().Name} {(e as PostgresException)?.SqlState}");
        context.Response.StatusCode=503;
    }
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/api/health",()=>Results.Ok(new { service="GamePilot.Server",schema=1,storage=provider,market=access!=null&&!Deployment.Cloud }));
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
Console.WriteLine($"GamePilot Console  {origin}/");
if(args.SequenceEqual(new[]{"--test-host"}))
{
    await app.StartAsync();
    await Task.Run(()=>Console.ReadLine());
    await app.StopAsync();
}
else app.Run();
