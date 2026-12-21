using GamePilot;
using GamePilot.Server;
using System.Text;
using System.Web;
using System.Security.Cryptography;

static void Check(bool value,string label)
{
    if(!value)throw new Exception(label);
    Console.WriteLine("PASS "+label);
}
var clock=new Clock();
using var provider=new HttpClient(new Mock());
var flow=new WechatFlow("sample","fixture","https://example.invalid",provider,clock);
static string State(WechatFlow.Challenge start)=>HttpUtility.ParseQueryString(new Uri(start.Url).Query)["state"]!;
var id=Guid.NewGuid();
var start=flow.Start(id)!;
var grant=await flow.Exchange(State(start),"sample",default);
Check(grant!=null && await flow.Exchange(State(start),"sample",default)==null,"mock WeChat state consumed once");
Check(flow.Finish(start.Proof,grant!.Code,null)==null,"binding requires initiating account");
start=flow.Start(null)!;
grant=await flow.Exchange(State(start),"sample",default);
Check(flow.Finish(start.Proof,grant!.Code,null)==grant && flow.Finish(start.Proof,grant.Code,null)==null,"mock WeChat one-time completion");
start=flow.Start(null)!;
clock.Advance();
Check(await flow.Exchange(State(start),"sample",default)==null,"expired authorization");
var folder=args.Single();
var password=Environment.GetEnvironmentVariable("GP_TEST_PLAYER")!;
using(var first=new DesktopAccount(folder))
{
    await first.Login("player",password,true);
    Check(first.Current?.Kind=="player" && first.Current.Subject!=null && !first.Current.Wechat,"native login over TLS");
    await first.Link("fixture-driver");
}
var file=Directory.GetFiles(folder).Single();
var bytes=File.ReadAllBytes(file);
var plain=Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes,Encoding.UTF8.GetBytes("https://127.0.0.1:5187/"),DataProtectionScope.CurrentUser));
Check(!plain.Contains(password) && plain.Contains("fixture-driver") && !Encoding.UTF8.GetString(bytes).Contains("fixture-driver"),"Windows protected vault without password");
using(var next=new DesktopAccount(folder))
{
    Check(!next.SignedIn,"cached data grants no access");
    await next.Refresh();
    Check(next.Driver=="fixture-driver","resume and resolve profile");
    await next.Logout();
}
using(var last=new DesktopAccount(folder))
{
    await last.Refresh();
    Check(!last.SignedIn && last.Driver==null,"logout forgets session");
    await last.Login("player",password,false);
    await last.Link(null);
    Check(last.Driver==null,"unlink profile");
    using var offline=new DesktopAccount(folder);
    await offline.Refresh();
    Check(!offline.SignedIn,"opt out persists no session");
    await last.Logout();
}

sealed class Clock:TimeProvider
{
    DateTimeOffset now=DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow()=>now;
    public void Advance()=>now=now.AddMinutes(4);
}
sealed class Mock:HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
    {
        if(request.RequestUri?.Host!="api.weixin.qq.com")throw new InvalidOperationException();
        return Task.FromResult(new HttpResponseMessage{Content=new StringContent("""{"openid":"fixture"}""")});
    }
}
