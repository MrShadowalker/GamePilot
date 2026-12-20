using GamePilot.Core.Analytics;
using GamePilot.Server;
using System.Text.Json.Serialization;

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
var root=Path.Combine(app.Environment.ContentRootPath,"local");
Directory.CreateDirectory(root);
SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
IUsageRepository data=new LocalRepository(Path.Combine(root,"analytics.sqlite"));
DateOnly Today()=>DateOnly.FromDateTime(DateTime.UtcNow);
data.Prune(Today());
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
    try { await next(); }
    catch(BadHttpRequestException e) { context.Response.StatusCode=e.StatusCode; }
    catch(Exception) when(!context.Response.HasStarted) { context.Response.StatusCode=503; }
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/api/health",()=>Results.Ok(new { service="GamePilot.Server",schema=1 }));
app.MapPost("/api/v1/{source}/days",(string source,UsageUpload input,HttpRequest request)=>{
    var today=Today();
    if(request.Headers["X-GamePilot-Local"]!="1" || !Rules.Valid(source,input,today))
        return Results.BadRequest();
    var result=data.Save(source,input,today);
    return result=="conflict" ? Results.Conflict() : Results.Ok(new { result });
});
app.MapGet("/api/v1/{source}/overview",(string source,int days,string? version)=>{
    if(source is not ("demo" or "lab") || days is not (7 or 30) ||
       (version!=null && !Rules.VersionValid(version))) return Results.BadRequest();
    var today=Today();
    return Results.Ok(Insights.Read(data.Window(source,today,days),today,days,version));
});
Console.WriteLine("GamePilot Console  http://127.0.0.1:5187/  (local only)");
if(args.SequenceEqual(new[]{"--test-host"}))
{
    await app.StartAsync();
    await Task.Run(()=>Console.ReadLine());
    await app.StopAsync();
}
else app.Run();
