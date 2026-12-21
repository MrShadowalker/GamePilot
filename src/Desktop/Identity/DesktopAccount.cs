using System.Net;
using GamePilot.Core.Players;
using System.Reflection;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using GamePilot.Core.Analytics;

namespace GamePilot;

internal sealed partial class DesktopAccount : IDisposable
{
    internal record User(string? Name,string? Kind,Guid? Subject,bool Wechat,bool Linked);
    record Challenge(string Url,string Proof,string? Route);
    record Vault(string? Session,Dictionary<Guid,string> Links);
    const string Cookie="__Host-gp";
    internal static readonly Uri Origin=ReadOrigin();
    static Uri ReadOrigin()
    {
        var endpoint=typeof(DesktopAccount).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(a=>a.Key=="AccountOrigin")?.Value??"https://127.0.0.1:5187/";
        var uri=new Uri(endpoint);
        if(uri.Scheme!="https" || uri.AbsolutePath!="/" || uri.Query!="" || uri.UserInfo!="" || uri.Fragment!="")
            throw new InvalidDataException();
        return uri;
    }
    readonly string path;
    readonly HttpClientHandler handler=LocalTls.Handler();
    readonly HttpClient client;
    Vault vault;
    string? proof;
    public User? Current {get;private set;}
    public bool SignedIn=>Current?.Subject!=null;
    public string? Driver=>Current?.Subject is Guid id?vault.Links.GetValueOrDefault(id):null;
    public DesktopAccount(string directory)
    {
        if(!Origin.IsLoopback)
            directory=Path.Combine(directory,Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Origin.AbsoluteUri))));
        path=Path.Combine(directory,"account-v1.dpapi");
        handler.UseCookies=true;
        client=new(handler){BaseAddress=Origin,Timeout=TimeSpan.FromSeconds(15)};
        client.DefaultRequestHeaders.Add("X-GamePilot-Local","1");
        vault=File.Exists(path)?JsonSerializer.Deserialize<Vault>(
            ProtectedData.Unprotect(File.ReadAllBytes(path),System.Text.Encoding.UTF8.GetBytes(Origin.AbsoluteUri),DataProtectionScope.CurrentUser))!
            :new(null,new());
        if(vault?.Links==null)throw new InvalidDataException();
        if(vault.Session is string value)
            handler.CookieContainer.Add(Origin,new Cookie(Cookie,value,"/"){Secure=true,HttpOnly=true});
    }

    void Save(Vault state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp,ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(state),
                System.Text.Encoding.UTF8.GetBytes(Origin.AbsoluteUri),DataProtectionScope.CurrentUser));
            File.Move(temp,path,true);
            vault=state;
        }
        finally{File.Delete(temp);}
    }

    public async Task Refresh()
    {
        var status=await client.GetFromJsonAsync<User>("api/auth/status")??throw new InvalidDataException();
        if(status.Subject==null && vault.Session!=null)Save(vault with{Session=null});
        if(Current?.Subject!=status.Subject)Profile=null;
        Current=status;
        if(Current?.Kind=="player" && Current.Subject!=null)await PullProfile();
    }

    public async Task Login(string loginId,string password,bool remember)
    {
        using var response=await client.PostAsJsonAsync("api/auth/login",new{loginId,password});
        response.EnsureSuccessStatusCode();
        await Accept(remember);
    }

    async Task Accept(bool remember)
    {
        Current=null;
        await Refresh();
        if(!SignedIn || handler.CookieContainer.GetCookies(Origin)[Cookie] is not Cookie cookie)
            throw new InvalidDataException();
        Save(vault with{Session=remember?cookie.Value:null});
    }

    public async Task Link(string? driver)
    {
        var owner=Current?.Subject;
        await Refresh();
        if(Current?.Kind!="player" || owner is not Guid id || Current.Subject!=id)throw new InvalidOperationException();
        var links=new Dictionary<Guid,string>(vault.Links);
        if(driver==null)links.Remove(id);
        else
        {
            if(links.ContainsKey(id)||links.ContainsValue(driver))throw new InvalidOperationException();
            links.Add(id,driver);
        }
        Save(vault with{Links=links});
    }

    public PlayerProfile? Profile {get;private set;}
    public async Task PullProfile()
    {
        Profile=await client.GetFromJsonAsync<PlayerProfile>("api/me/profile")??throw new InvalidDataException();
    }

    public async Task<bool> PushProfile(PlayerProfile draft)
    {
        using var response=await client.PostAsJsonAsync("api/me/profile",draft);
        if(response.StatusCode==HttpStatusCode.Conflict)
        {
            await PullProfile();
            return false;
        }
        response.EnsureSuccessStatusCode();
        Profile=await response.Content.ReadFromJsonAsync<PlayerProfile>()??throw new InvalidDataException();
        return true;
    }

    WechatReturn? listener;
    public Task<string?>? Callback {get;private set;}
    public void CancelWechat()
    {
        listener?.Dispose();
        listener=null;
        Callback=null;
        proof=null;
    }

    public async Task<Uri> BeginWechat()
    {
        CancelWechat();
        try{listener=new();}
        catch(Exception e) when(e is IOException or System.Net.Sockets.SocketException){}
        try
        {
            var port=listener==null?"":"&port="+listener.Port;
            using var response=await client.PostAsync("api/auth/wechat/start?bind="+(SignedIn?"true":"false")+port,null);
            response.EnsureSuccessStatusCode();
            var result=await response.Content.ReadFromJsonAsync<Challenge>()??throw new InvalidDataException();
            var url=new Uri(result.Url);
            if(url.Scheme!="https" || url.Host!="open.weixin.qq.com" || !url.IsDefaultPort)throw new InvalidDataException();
            proof=result.Proof;
            if(listener!=null && result.Route!=null)Callback=listener.Receive(result.Route);
            return url;
        }
        catch{CancelWechat();throw;}
    }

    public async Task FinishWechat(string code,bool remember)
    {
        var proofKey=proof;
        CancelWechat();
        using var response=await client.PostAsJsonAsync("api/auth/wechat/finish",new{proofKey,code});
        response.EnsureSuccessStatusCode();
        if(SignedIn)await Refresh();else await Accept(remember);
    }

    public async Task UnlinkWechat()
    {
        using var response=await client.DeleteAsync("api/me/wechat");
        response.EnsureSuccessStatusCode();
        await Refresh();
    }

    public async Task Logout()
    {
        Current=null;
        Profile=null;
        CancelWechat();
        try
        {
            using var response=await client.PostAsync("api/auth/logout",null);
            response.EnsureSuccessStatusCode();
        }
        finally
        {
            foreach(Cookie cookie in handler.CookieContainer.GetCookies(Origin))cookie.Expired=true;
            if(vault.Session!=null)Save(vault with{Session=null});
        }
    }
    public void Dispose(){CancelWechat();client.Dispose();}
}
