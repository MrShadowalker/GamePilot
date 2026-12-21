using GamePilot;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GamePilot.Core.Activity;
using GamePilot.Core.Players;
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
Check(flow.Start(null,80)==null,"invalid callback port refused");
using(var callback=new WechatReturn())
{
    start=flow.Start(null,callback.Port)!;
    var result=callback.Receive(start.Route!);
    grant=await flow.Exchange(State(start),"sample",default);
    using var browser=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false});
    var receipt=await browser.GetStringAsync(grant!.ReturnUrl);
    Check(receipt.Contains("GamePilot") && flow.Finish(start.Proof,(await result.WaitAsync(TimeSpan.FromSeconds(4)))!,null)==grant,
        "mock WeChat browser returns to initiating desktop");
}
var cancelled=new WechatReturn();
var pending=cancelled.Receive(new string('F',64));
cancelled.Dispose();
Check(await pending==null,"cancel closes callback");
if(args is ["--browser",var script])
{
    using var callback=new WechatReturn();
    start=flow.Start(id,callback.Port)!;
    var result=callback.Receive(start.Route!);
    grant=await flow.Exchange(State(start),"sample",default);
    var spec=new System.Diagnostics.ProcessStartInfo("node"){RedirectStandardInput=true,UseShellExecute=false,CreateNoWindow=true};
    spec.ArgumentList.Add(script);
    using var process=System.Diagnostics.Process.Start(spec)!;
    await process.StandardInput.WriteAsync(grant!.ReturnPage);
    process.StandardInput.Close();
    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
    Check(process.ExitCode==0 && flow.Finish(start.Proof,(await result.WaitAsync(TimeSpan.FromSeconds(3)))!,id)==grant,
        "headless browser followed HTTPS handoff to original desktop");
    return;
}
var folder=args.Single();
var imagePath=folder+".png";
var encoder=new PngBitmapEncoder();
var source=BitmapSource.Create(120,80,96,96,PixelFormats.Bgr24,null,Enumerable.Repeat((byte)120,120*80*3).ToArray(),360);
encoder.Frames.Add(BitmapFrame.Create(source));
using(var png=File.Create(imagePath))encoder.Save(png);
var sample=ProfileAvatar.Read(imagePath);
Check(sample.Length==4800 && sample.All(p=>p==120) && ProfileAvatar.Picture(sample).PixelWidth==40,
    "PNG crop, fixed size, metadata-free thumbnail");
var password=Environment.GetEnvironmentVariable("GP_TEST_PLAYER")!;
using(var first=new DesktopAccount(folder))
{
    await first.Login("player",password,true);
    Check(first.Current?.Kind=="player" && first.Current.Subject!=null && !first.Current.Wechat,"native login over TLS");
    await first.Link("fixture-driver");
    using var peer=new DesktopAccount(folder+"-peer");
    await peer.Login("player",password,false);
    Check(peer.Driver==null && peer.Profile?.Revision==0,"second device has no local association");
    var pixels=RandomNumberGenerator.GetBytes(PlayerProfile.PixelBytes);
    var draft=new PlayerProfile(0,"练习者",pixels,"新手","平稳制动");
    Check(await first.PushProfile(draft),"first device creates player profile");
    Check(!await peer.PushProfile(draft with{Nickname="旧草稿"}) && peer.Profile?.Nickname==draft.Nickname,
        "concurrent create preserves first profile");
    Check(peer.Profile!.Avatar!.SequenceEqual(pixels) && peer.Profile.Goal==draft.Goal,"avatar and training goal round trip");
    using(var other=new DesktopAccount(folder+"-other"))
    {
        await other.Login("second",Environment.GetEnvironmentVariable("GP_TEST_OTHER_PLAYER")!,false);
        Check(other.Profile is {Revision:0,Nickname:"",DriverName:null,Avatar:null},"different account cannot see player profile");
        Check(await other.PushProfile(new(0,"独立资料",null,null,null)),"second player independent revision");
        await PlayerSyncChecks.Run(first,peer,other,Check);
        await other.Logout();
    }
    Check(await peer.PushProfile(peer.Profile with{Nickname="车手甲"}),"second device edits nickname");
    Check(!await first.PushProfile(first.Profile! with{Nickname="过期"}) && first.Profile!.Nickname=="车手甲",
        "stale revision rejected, current profile returned");
    await PlayerSyncChecks.Profile(first,peer,Check);
    var book=new DriverBook();
    book.Edit(null,first.Profile!.DriverName!,first.Profile.Goal!);
    Check(book.Drivers.Last().Goal==draft.Goal && book.Runs.Count==0,"import creates independent driver");
    try{await first.PushProfile(first.Profile with{Avatar=[1]});throw new Exception("invalid image accepted");}
    catch(HttpRequestException e) when(e.StatusCode==System.Net.HttpStatusCode.BadRequest){}
    Check(await first.PushProfile(first.Profile with{DriverName=null,Goal=null,Avatar=null}),"remove server driver snapshot and avatar");
    await peer.PullProfile();
    Check(peer.Profile is {Revision:5,Avatar:null,DriverName:null},"removal propagated");
    await peer.Logout();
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
