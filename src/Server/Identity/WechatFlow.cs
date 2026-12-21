using System.Security.Cryptography;
using System.Text.Json;
using System.Text;

namespace GamePilot.Server;

internal sealed class WechatFlow(string appId,string secret,string origin,HttpClient http,TimeProvider clock)
{
    internal record Challenge(string Url,string Proof);
    internal record Grant(Guid? Owner,byte[] Identity,string Code);
    record Pending(Guid? Owner,string Proof,DateTimeOffset Until);
    readonly Dictionary<string,Pending> waiting=new();
    readonly Dictionary<string,(Grant Grant,DateTimeOffset Until)> completed=new();
    readonly object gate=new();
    static string Random()=>Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public Challenge? Start(Guid? owner)
    {
        var state=Random();
        var proof=Random();
        lock(gate)
        {
            var now=clock.GetUtcNow();
            foreach(var key in waiting.Where(p=>p.Value.Until<=now).Select(p=>p.Key).ToArray())waiting.Remove(key);
            foreach(var key in completed.Where(p=>p.Value.Until<=now).Select(p=>p.Key).ToArray())completed.Remove(key);
            if(waiting.Count+completed.Count>=256)return null;
            waiting.Add(state,new(owner,proof,now.AddMinutes(3)));
        }
        var callback=Uri.EscapeDataString(origin+"/api/auth/wechat/callback");
        return new($"https://open.weixin.qq.com/connect/qrconnect?appid={Uri.EscapeDataString(appId)}&redirect_uri={callback}&response_type=code&scope=snsapi_login&state={state}#wechat_redirect",proof);
    }

    public async Task<Grant?> Exchange(string state,string code,CancellationToken cancel)
    {
        Pending? pending;
        lock(gate)
            if(!waiting.Remove(state,out pending) || pending.Until<=clock.GetUtcNow())return null;
        if(code.Length is 0 or >256)return null;
        var url="https://api.weixin.qq.com/sns/oauth2/access_token?appid="+Uri.EscapeDataString(appId)+
            "&secret="+Uri.EscapeDataString(secret)+"&code="+Uri.EscapeDataString(code)+"&grant_type=authorization_code";
        using var json=JsonDocument.Parse(await http.GetByteArrayAsync(url,cancel));
        if(json.RootElement.TryGetProperty("errcode",out _) ||
            !json.RootElement.TryGetProperty("openid",out var id) || id.GetString() is not {Length:>0 and <=128} value)return null;
        var hash=SHA256.HashData(Encoding.UTF8.GetBytes(appId+"\0"+value));
        var grant=new Grant(pending.Owner,hash,RandomNumberGenerator.GetInt32(10000000,100000000).ToString());
        lock(gate)completed.Add(pending.Proof,(grant,clock.GetUtcNow().AddMinutes(2)));
        return grant;
    }

    public Grant? Finish(string proof,string code,Guid? owner)
    {
        lock(gate)
            return completed.Remove(proof,out var item) && item.Until>clock.GetUtcNow() &&
                item.Grant.Code==code && item.Grant.Owner==owner ? item.Grant : null;
    }
}
