using System.Net.Http;
using System.Net;
namespace GamePilot;

partial class Shell
{
    DesktopAccount? account;
    bool accountBusy,waitingWechat,previewProfile,rememberWechat;
    string accountNote="";
    async Task AccountAction(Func<DesktopAccount,Task> action,string success="")
    {
        if(preview || accountBusy)return;
        accountBusy=true;
        accountNote="正在连接账号服务…";
        if(page=="设置" && settingsArea==SettingsArea.Account)Render();
        try
        {
            if(account==null)
            {
                account=new(Path.Combine(local,"identity"));
                Closed+=(_,_)=>account.Dispose();
            }
            var subject=account.Current?.Subject;
            try{await action(account);}
            finally{if(account.Current?.Subject!=subject)sessions.Players.Clear();}
            accountNote=success;
        }
        catch(HttpRequestException ex)
        {
            if(ex.StatusCode==HttpStatusCode.Unauthorized)sessions.Players.Clear();
            accountNote=ex.StatusCode switch {
                HttpStatusCode.Unauthorized=>"登录信息无效或会话已过期，请重新登录。",
                HttpStatusCode.Conflict=>"该账号或微信已绑定，请先解除原关联。",
                HttpStatusCode.NotFound=>"该服务暂不可用，或微信尚未绑定。",
                HttpStatusCode.TooManyRequests=>"操作过于频繁，请稍后再试。",
                _=>"连接失败，请检查账号服务和证书。远端操作未确认，本地游戏仍可使用。"
            };
        }
        catch(ProfileChange ex){accountNote=ex.Message;}
        catch(InvalidOperationException){accountNote="请检查登录状态，或先解除已有的档案关联。";}
        catch(Exception){accountNote="操作未完成，请检查本机凭据存储、服务与授权状态。";}
        finally
        {
            accountBusy=false;
            if(page=="设置" && settingsArea==SettingsArea.Account)Render();
        }
    }

    async Task ReceiveWechat(DesktopAccount owner,Task<string?> pending)
    {
        await Task.Yield();
        var code=await pending;
        if(!waitingWechat || owner.Callback!=pending || closing)return;
        waitingWechat=false;
        if(code==null)
        {
            owner.CancelWechat();
            accountNote="授权已超时，请重新发起微信登录。";
            if(page=="设置" && settingsArea==SettingsArea.Account)Render();
            return;
        }
        await AccountAction(a=>a.FinishWechat(code,rememberWechat),"微信授权完成");
    }

    void AccountPage()
    {
        SettingsHeading("GamePilot 账号");
        if(accountNote!="")body.Children.Add(Text(accountNote,14,sub));
        if(accountBusy)return;
        var user=account?.Current;
        var profile=account?.Profile;
        if(preview && previewProfile)
        {
            user=new("player","player",Guid.Empty,false,false);
            profile=new(3,"山海之间",null,"林间车手","平稳减速与出弯加速");
        }
        if(!preview && DesktopAccount.Origin.IsLoopback && account==null && accountNote=="")
        {
            Dispatcher.InvokeAsync(()=>{if(page=="设置" && settingsArea==SettingsArea.Account && account==null)
                _=AccountAction(a=>a.Refresh());});
        }
        var remember=new CheckBox{Content="在此 Windows 用户下记住会话（不保存密码）",Foreground=Brush(sub),Margin=new(0,10,0,12)};
        var form=new StackPanel{MaxWidth=440,HorizontalAlignment=HorizontalAlignment.Left,MinWidth=360};
        body.Children.Add(form);
        if(waitingWechat)
        {
            var code=Input(form,"等待微信返回 · 未自动完成可输入 8 位确认码",8);
            remember.IsChecked=rememberWechat;
            remember.Checked+=(_,_)=>rememberWechat=true;
            remember.Unchecked+=(_,_)=>rememberWechat=false;
            if(account?.SignedIn!=true)form.Children.Add(remember);
            form.Children.Add(ActionBtn("完成授权",()=>{
                waitingWechat=false;
                _=AccountAction(a=>a.FinishWechat(code.Text,remember.IsChecked==true),"微信授权完成");
            },true));
            form.Children.Add(ActionBtn("取消",()=>{waitingWechat=false;account?.CancelWechat();Render();}));
            return;
        }
        if(user?.Subject!=null)
        {
            Setting(user.Name!,"退出后仍保留本机关联。",ActionBtn("退出登录",()=>
                {sessions.Players.Clear();_=AccountAction(a=>a.Logout(),"已退出登录");}));
            body.Children.Add(ActionBtn("刷新资料与会话",()=>_=AccountAction(async a=>{
                var id=a.Current?.Subject;
                await a.Refresh();
                if(id!=null && id==a.Current?.Subject)
                    foreach(var p in plugins.Where(p=>sessions.Players.Read(p.Info)!=null).ToArray())
                        sessions.Players.Refresh(p.Info,await a.PullOptions(p.PreferenceId));
            },"已检查资料、会话与授权插件偏好")));
            if(user.Kind!="player")return;
            if(profile!=null)ProfileCenter(profile,user.Name!);
            SettingsHeading("本地驾驶档案");
            if(account?.Driver is string id)
            {
                var driver=drivers.Drivers.FirstOrDefault(d=>d.Id==id);
                Setting(driver?.Name??"原档案已移除","解除关联会保留全部比赛记录。",ActionBtn("解除关联",()=>
                    _=AccountAction(a=>a.Link(null),"已解除档案关联")));
                if(driver!=null)body.Children.Add(ActionBtn("查看我的驾驶档案",()=>{
                    driverFilter=id; runKey=driveGame=null; Go("驾驶中心");
                },true));
            }
            else
            {
                var list=drivers.Drivers.ToList();
                if(list.Count>0)
                {
                    var select=Selection(body,"关联只用于本机筛选，上传需在个人资料中选择",list.Select(d=>d.Name),0);
                    body.Children.Add(ActionBtn("关联所选档案",()=>{
                        if(select.SelectedIndex>=0)_=AccountAction(a=>a.Link(list[select.SelectedIndex].Id),"已关联本地档案");
                    },true));
                }
                else body.Children.Add(Text("请先在驾驶中心创建档案。",14,sub));
            }
            PlayerPlugins();
        }
        else
        {
            var name=Input(form,"账号或邮箱",254);
            var password=new PasswordBox{MaxLength=128,Padding=new(8),FontSize=15,Background=Brush(hover),Foreground=Brush(fg),CaretBrush=Brush(lime)};
            form.Children.Add(Text("密码",14,sub));
            form.Children.Add(Gap(6));
            form.Children.Add(password);
            form.Children.Add(remember);
            form.Children.Add(ActionBtn("登录",()=>{
                var value=password.Password;
                password.Clear();
                _=AccountAction(a=>a.Login(name.Text.Trim(),value,remember.IsChecked==true),"登录成功");
            },true));
            form.Children.Add(Gap(14));
            Setting(DesktopAccount.Origin.Authority+"  ·  可离线使用游戏助手","注册和找回密码可从账号门户进入。",ActionBtn("检查连接",()=>
                _=AccountAction(a=>a.Refresh(),"已检查会话状态")));
            body.Children.Add(ActionBtn("注册或找回密码",()=>{
                if(preview)return;
                try{Process.Start(new ProcessStartInfo(DesktopAccount.Origin.AbsoluteUri){UseShellExecute=true});}
                catch(Exception){accountNote="无法打开账号门户";Render();}
            }));
        }
        if(account?.Current?.Linked==true)
            Setting("微信已绑定","解除后可使用账号密码登录。",ActionBtn("解除微信绑定",()=>_=AccountAction(a=>a.UnlinkWechat())));
        else if(account?.Current?.Wechat==true)
            Setting("微信","首次使用请先登录并绑定，按微信提示确认。",ActionBtn(account.SignedIn?"绑定微信":"微信登录",()=>
                _=AccountAction(async a=>{
                    var uri=await a.BeginWechat();
                    try{Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});}
                    catch{a.CancelWechat();throw;}
                    rememberWechat=remember.IsChecked==true;
                    waitingWechat=true;
                    if(a.Callback is {} pending)_=ReceiveWechat(a,pending);
                })));
        else body.Children.Add(Text("微信登录  ·  当前服务未启用或尚未连接",14,sub));
    }
}
