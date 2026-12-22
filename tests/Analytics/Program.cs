using GamePilot.Core.Analytics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

if(args is ["--market",var lab]){await DistributionTests.Run(lab);return;}
var today=DateOnly.FromDateTime(DateTime.UtcNow);
var client=new HttpClient(LocalTls.Handler()) {
    BaseAddress=new Uri("https://127.0.0.1:5187/"),Timeout=TimeSpan.FromSeconds(5) };
client.DefaultRequestHeaders.Add("X-GamePilot-Local","1");
client.DefaultRequestHeaders.Authorization=new("Bearer",Environment.GetEnvironmentVariable("GP_INGEST_KEY"));
using var reader=new HttpClient(LocalTls.Handler()) { BaseAddress=client.BaseAddress };
reader.DefaultRequestHeaders.Authorization=new("Basic",Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(
    "viewer:"+Environment.GetEnvironmentVariable("GP_VIEW_KEY"))));
if(args.SequenceEqual(new[]{"--demo"}))
{
    var demo=new LoopbackEndpoint(true);
    int count=0;
    for(int id=1;id<=240;id++)
    {
        var guid=new Guid(id,0,0,new byte[8]);
        var traits=new Random(id*353);
        int age=traits.Next(2,64);
        double rate=.05+.68*traits.NextDouble();
        bool drive=traits.NextDouble()<.39;
        foreach(int day in Enumerable.Range(today.DayNumber-Math.Min(29,age),Math.Min(29,age)+1))
        {
            var random=new Random(unchecked(id*8581+day*4139));
            for(int j=0;j<day%13;j++) random.Next();
            if(random.NextDouble()>rate) continue;
            var items=new List<UsageItem>();
            double[] chance=[.65,.44,.12,.72,.15,.59,.42,.06];
            for(int k=0;k<8;k++)
            {
                if(!drive && k is 3 or 5 or 6) continue;
                bool passive=drive && id%4==0;
                bool attempted=random.NextDouble()<chance[k] && (!passive || k is 3 or 5);
                bool failed=attempted && random.NextDouble()<(k==5?.12:.038);
                items.Add(new(UsageKeys.All[k],true,attempted,attempted&&!failed,failed?Failure.Timeout:Failure.None));
            }
            if(items.All(i=>!i.Attempted)) continue;
            await demo.SubmitAsync(1,guid,new Version(0,7,3+id%3),new(DateOnly.FromDayNumber(day),items),1,default);
            count++;
        }
    }
    Console.WriteLine($"Demo delivered {count} daily snapshots");
    return;
}
if(args.SequenceEqual(new[]{"--race"}))
{
    var upload=new UsageUpload(1,Guid.NewGuid(),"0.7.4",new(today,[new("guide.read",true,true,true,Failure.None)]),1);
    await Task.WhenAll(Enumerable.Range(0,24).Select(async i=>{
        long revision=1+(i*7)%24;
        using var res=await client.PostAsJsonAsync("api/v1/lab/days",upload with { Revision=revision });
        res.EnsureSuccessStatusCode();
        var result=(await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetString();
        if(result!="saved" && (revision==24 || result!="stale")) throw new Exception("Unexpected concurrent result");
    }));
    Console.WriteLine("PASS 24 concurrent revisions");
    return;
}
if(!args.SequenceEqual(new[]{"--test"})) throw new ArgumentException("Use --test with an empty isolated server or --demo");
int n=0;
void Check(bool ok,string label)
{
    if(!ok) throw new Exception(label);
    Console.WriteLine($"PASS {++n} {label}");
}
async Task<JsonElement> Read(string query="lab/overview?days=7")=>
    await reader.GetFromJsonAsync<JsonElement>("api/v1/"+query);
int Num(JsonElement root,string key)=>root.GetProperty(key).GetInt32();
async Task Expect(object input,HttpStatusCode code,string? result=null)
{
    using var res=await client.PostAsJsonAsync("api/v1/lab/days",input);
    Check(res.StatusCode==code && (result==null || (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetString()==result),
        result??code.ToString());
}
using(var anonymous=new HttpClient(LocalTls.Handler()) { BaseAddress=client.BaseAddress })
{
    var rootStatus=(await anonymous.GetAsync("/")).StatusCode;
    Check(rootStatus==(Environment.GetEnvironmentVariable("GP_STORAGE")=="postgres"?HttpStatusCode.NotFound:HttpStatusCode.Unauthorized),"only public sign-in shell allowed");
    Check((await anonymous.GetAsync("api/v1/lab/overview?days=7")).StatusCode==HttpStatusCode.Unauthorized,"anonymous read denied");
    Check((await anonymous.PostAsJsonAsync("api/v1/lab/days",new {})).StatusCode==HttpStatusCode.Unauthorized,"anonymous write denied");
    Check((await client.GetAsync("api/v1/lab/overview?days=7")).StatusCode==HttpStatusCode.Unauthorized,"ingest cannot read");
    Check((await reader.PostAsJsonAsync("api/v1/lab/days",new {})).StatusCode==HttpStatusCode.Unauthorized,"viewer cannot write");
}
Check(Num(await Read(),"snapshots")==0,"isolated lab starts empty");
string root=Path.Combine(Path.GetTempPath(),"gp-usage-"+Guid.NewGuid().ToString("N"));
var sdk=new Usage(root);
Check(sdk.StartLab()==null,"off by default");
await sdk.ResetAsync(true);
sdk.Success(Feature.GuideRead);
var session=sdk.StartLab()!;
var endpoint=new LoopbackEndpoint();
var version=new Version(0,7,5);
Task<int> Send()=>session.SendAsync(endpoint,version,today);
Check(await Send()==0,"no backfill");
sdk.Success(Feature.HudVisible);
try
{
    await session.SendAsync(new Unavailable(),version,today);
    throw new Exception("Simulated failure missing");
}
catch(HttpRequestException) { Check(true,"offline failure surfaced"); }
Check(await Send()==1 && await Send()==0,"retry via real loopback sender then no duplicate");
var overview=await Read();
Check(Num(overview.GetProperty("totals"),"manual")==0,"no leaked history");
sdk.Success(Feature.GuideRead);
Check(await Send()==1 && Num((await Read()).GetProperty("totals"),"manual")==1,"new event despite local deduplication");
await sdk.ResetAsync(false);
sdk.Success(Feature.LibraryLaunch);
Check(await Send()==0 && !Directory.EnumerateFiles(root).Any(),"withdrawal stops session");
Directory.Delete(root);
var guide=new UsageItem("guide.read",true,true,true,Failure.None);
var input=new UsageUpload(1,Guid.NewGuid(),"0.7.4",new(today,[guide]),2);
const HttpStatusCode Ok=HttpStatusCode.OK,Bad=HttpStatusCode.BadRequest;
await Expect(input,Ok,"saved");
await Expect(input,Ok,"duplicate");
await Expect(input with {Revision=1},Ok,"stale");
await Expect(input with {Version="0.7.3"},HttpStatusCode.Conflict);
await Expect(input with {Revision=3},Ok,"saved");
await Expect(input with {Snapshot=new(today.AddDays(-1),[guide])},Ok,"saved");
await Expect(input with {Snapshot=new(today.AddDays(-7),[guide])},Bad);
await Expect(input with {Snapshot=new(today.AddDays(1),[guide])},Bad);
await Expect(input with {Snapshot=new(today,[guide,guide])},Bad);
await Expect(input with {Snapshot=new(today,[guide with {Key="unknown"}])},Bad);
await Expect(input with {Snapshot=new(today,[guide with {Attempted=false}])},Bad);
await Expect(input with {Snapshot=new(today,[guide with {Failures=(Failure)64}])},Bad);
await Expect(input with {Installation=Guid.Empty},Bad);
await Expect(input with {Schema=2},Bad);
await Expect(new {input.Schema,input.Installation,input.Version,input.Revision,input.Snapshot,extra="forbidden"},Bad);
await Expect(input with {Installation=Guid.NewGuid(),Snapshot=new(today,[guide with {Succeeded=false,Failures=Failure.Source}])},Ok,"saved");
overview=await Read();
var totals=overview.GetProperty("totals");
Check(Num(totals,"active")==2 && Num(totals,"repeat")==1 && Num(totals,"automatic")==1 && Num(totals,"manual")==2,"overlap and repeat days");
var feature=overview.GetProperty("features").EnumerateArray().Single(x=>x.GetProperty("key").GetString()=="guide.read");
Check(Num(feature,"attempted")==3 && Num(feature,"failed")==1 && Num(feature,"succeeded")==2 && Num(feature,"eligible")==2,"failed-only denominator");
Check(Num(await Read("demo/overview?days=30"),"snapshots")==0,"source isolation");
Check(Num(await Read("lab/overview?days=30&version=0.7.5"),"snapshots")==1,"version isolation");
Check(!overview.ToString().Contains("installation",StringComparison.OrdinalIgnoreCase),"no identifiers in console");
client.DefaultRequestHeaders.Remove("X-GamePilot-Local");
await Expect(input,Bad);
client.DefaultRequestHeaders.Add("Origin","https://example.invalid");
await Expect(input,HttpStatusCode.Forbidden);

sealed class Unavailable : IUsageEndpoint
{
    public Task SubmitAsync(int schema,Guid installation,Version version,UsageDay snapshot,long revision,CancellationToken token)
        =>throw new HttpRequestException();
}
