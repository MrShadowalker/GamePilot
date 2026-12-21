using GamePilot.Core.Players;

namespace GamePilot;

partial class Shell
{
    static bool? ResolveEdit(Window parent,string label,FrameworkElement mine,FrameworkElement remote)
    {
        bool? choice=null;
        var panel=new StackPanel{Margin=new(20)};
        var picker=new Window{Title="同时修改 · "+label,Owner=parent,Content=panel,Width=410,
            SizeToContent=SizeToContent.Height,Background=Brush(bg),FontFamily=parent.FontFamily,
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        panel.Children.Add(Text("两台设备都修改了"+label+"，请保留其中一项",15,fg,true));
        void Option(FrameworkElement view,string title,bool local)
        {
            panel.Children.Add(Gap(14));
            panel.Children.Add(view);
            panel.Children.Add(ActionBtn(title,()=>{choice=local;picker.Close();}));
        }
        Option(mine,"保留本次编辑",true);
        Option(remote,"采用另一台设备的修改",false);
        panel.Children.Add(Gap(10));
        panel.Children.Add(Text("关闭此窗口可取消保存，草稿仍保留。",13,sub));
        picker.ShowDialog();
        return choice;
    }

    static TextBlock CompareText(string value)
    {
        var text=Text(value,15,lime);
        text.TextWrapping=TextWrapping.Wrap;
        return text;
    }

    static bool? ChooseProfile(Window dialog,string key,PlayerProfile mine,PlayerProfile remote)
    {
        var label=key switch{"avatar"=>"头像","nickname"=>"昵称","goal"=>"训练目标","driverName"=>"档案名称",_=>"驾驶档案"};
        FrameworkElement Show(PlayerProfile p)=>key switch{
            "avatar"=>AvatarView(p.Avatar),"nickname"=>CompareText(p.Nickname),
            "goal"=>CompareText(string.IsNullOrEmpty(p.Goal)?"未设置":p.Goal),
            "driverName"=>CompareText(p.DriverName!),_=>CompareText(Snapshot(p))};
        return ResolveEdit(dialog,label,Show(mine),Show(remote));
    }

    void PlayerPlugins()
    {
        var eligible=plugins.Where(p=>p.Info.PlayerOptions!=null && On(p)).ToArray();
        if(eligible.Length==0)return;
        SettingsHeading("插件与玩家偏好");
        foreach(var plugin in eligible)
        {
            var manifest=plugin.Info;
            var enabled=sessions.Players.Read(manifest)!=null;
            Setting(manifest.Name,enabled?"已授权 · 此插件只能收到自己的代号和所选偏好":"未授权 · 继续使用默认设置",
                ActionBtn("偏好与授权",()=>_=AccountAction(async a=>{
                    var doc=await a.PullOptions(plugin.PreferenceId);
                    if(!closing && page=="设置" && settingsArea==SettingsArea.Account)
                        EditOptions(a,plugin,doc);
                })));
            if(enabled)body.Children.Add(ActionBtn("撤销 "+manifest.Name+" 的授权",()=>{
                sessions.Players.Revoke(manifest.Id);
                results.Remove(manifest.Id);
                Render();
            }));
        }
    }

    void EditOptions(DesktopAccount owner,Plugin plugin,PluginPreferences original)
    {
        var manifest=plugin.Info;
        var dialog=DrivingDialog(manifest.Name+" · 玩家偏好",out var form);
        dialog.Content=null;
        dialog.MaxHeight=SystemParameters.WorkArea.Height*0.9;
        dialog.Content=new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var fields=new Dictionary<string,ComboBox>();
        foreach(var item in manifest.PlayerOptions!)
        {
            var index=Array.IndexOf(item.Choices,original.Values.GetValueOrDefault(item.Key));
            fields.Add(item.Key,Selection(form,item.Title,new[]{"跟随默认"}.Concat(item.Choices),index+1));
        }
        form.Children.Add(CompareText("保存后，同账号可在其他设备读取这些设置。此插件仅获得专属代号和选项。授权最多 30 分钟，退出登录后停止提供。"));
        var note=CompareText("");
        form.Children.Add(note);
        var saving=false;
        dialog.Closing+=(_,e)=>{if(saving)e.Cancel=true;};
        form.Children.Add(ActionBtn("同步偏好并授权",SaveOptions,true));
        async void SaveOptions()
        {
            if(saving)return;
            var values=new Dictionary<string,string>(original.Values);
            foreach(var item in manifest.PlayerOptions!)
            {
                int i=fields[item.Key].SelectedIndex;
                if(i<=0)values.Remove(item.Key);
                else values[item.Key]=item.Choices[i-1];
            }
            saving=true;
            form.IsEnabled=false;
            try
            {
                var doc=await PlayerSync.Commit(original,original with{Values=values},
                    d=>owner.PushOptions(plugin.PreferenceId,d),()=>owner.PullOptions(plugin.PreferenceId),PlayerMerge.Preferences,
                    (key,mine,remote)=>ResolveEdit(dialog,manifest.PlayerOptions!.First(i=>i.Key==key).Title,
                        CompareText(mine.Values.GetValueOrDefault(key,"跟随默认")),CompareText(remote.Values.GetValueOrDefault(key,"跟随默认"))));
                if(doc==null){note.Text="已取消，草稿仍保留。";return;}
                sessions.Players.Enable(manifest,doc);
                saving=false;
                dialog.Close();
            }
            catch(System.Net.Http.HttpRequestException ex) when(ex.StatusCode==System.Net.HttpStatusCode.Unauthorized)
            {
                sessions.Players.Clear();
                note.Text="会话已结束，请重新登录。";
            }
            catch(Exception){note.Text="同步未确认。请重试或刷新登录状态。";}
            finally{saving=false;form.IsEnabled=true;}
        }
        dialog.ShowDialog();
    }
}
