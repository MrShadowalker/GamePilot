using GamePilot.Core.Activity;

namespace GamePilot;

partial class Shell
{
    static FrameworkElement AvatarView(byte[]? pixels)
    {
        var circle=new Border{Width=56,Height=56,CornerRadius=new(28),Background=Brush(hover)};
        if(pixels is {Length:PlayerProfile.PixelBytes})circle.Background=new ImageBrush(ProfileAvatar.Picture(pixels));
        else
        {
            var glyph=Glyph("\uE77B",lime,25);
            glyph.HorizontalAlignment=HorizontalAlignment.Center;
            glyph.VerticalAlignment=VerticalAlignment.Center;
            circle.Child=glyph;
        }
        return circle;
    }

    static string Snapshot(PlayerProfile p)=>p.DriverName==null?"未同步驾驶档案":
        p.DriverName+" · "+(string.IsNullOrEmpty(p.Goal)?"暂无训练目标":p.Goal);

    void ProfileCenter(PlayerProfile profile,string login)
    {
        var localDriver=drivers.Drivers.FirstOrDefault(d=>d.Id==account?.Driver);
        ProfileCard(profile,login,()=>{if(account!=null)EditProfile(account,profile,localDriver);});
        if(profile.DriverName!=null)
        {
            bool same=localDriver!=null && localDriver.Name==profile.DriverName && localDriver.Goal==profile.Goal;
            if(!same)
                Setting("同步到此电脑",localDriver==null?"建立新的本机档案并关联，已有档案保持原样。":
                    $"本机为 {localDriver.Name} · {localDriver.Goal}",ActionBtn("对比并导入",()=>{if(account!=null)ImportProfile(account,profile,localDriver);}));
            else body.Children.Add(Text("已关联档案与服务端一致",13,lime));
        }
    }

    void ProfileCard(PlayerProfile profile,string login,Action edit)
    {
        SettingsHeading("个人资料中心");
        var info=Row();
        info.Children.Add(AvatarView(profile.Avatar));
        var identity=new StackPanel();
        identity.Children.Add(Text(profile.Revision==0?login:profile.Nickname,18,fg,true));
        identity.Children.Add(Text(profile.Revision==0?"尚未创建同步资料":$"服务端版本 · {profile.Revision}",13,sub));
        Append(info,identity,14);
        body.Children.Add(Box(Pair(info,ActionBtn("编辑资料与同步",edit,true)),card,10,16));
        body.Children.Add(Gap(8));
        var line=Text("服务端  /  "+Snapshot(profile),14,sub);
        line.TextWrapping=TextWrapping.Wrap;
        body.Children.Add(line);
        body.Children.Add(Gap(8));
    }

    void ImportProfile(DesktopAccount owner,PlayerProfile profile,Driver? target)
    {
        var text=$"服务端  ·  {Snapshot(profile)}\n"+
            (target==null?"在此电脑新建并关联档案":$"将替换本机  ·  {target.Name} · {target.Goal}")+
            "\n\n只导入名称和目标，保留比赛及玩家归属。确定继续吗？";
        if(MessageBox.Show(this,text,"对比驾驶档案",MessageBoxButton.YesNo,MessageBoxImage.Question,
            MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        _=AccountAction(async a=>{
            var id=owner.Current?.Subject;
            await a.Refresh();
            if(id==null || id!=a.Current?.Subject || profile.Revision!=a.Profile?.Revision ||
                a.Driver!=target?.Id || (target!=null && !drivers.Drivers.Contains(target)))
                throw new ProfileChange("档案或登录状态已变化，请重新对比。");
            if(!ChangeBook(b=>b.Edit(target?.Id,profile.DriverName!,profile.Goal!)))
                throw new ProfileChange(syncNote);
            if(target==null)
            {
                try{await a.Link(drivers.Drivers.Last().Id);}
                catch(Exception){throw new ProfileChange("已创建本机档案，关联未完成。请重新登录并选择该档案。");}
            }
        },"已导入驾驶档案，历史比赛未更改。");
    }

    sealed class ProfileChange(string message):Exception(message);

    void EditProfile(DesktopAccount owner,PlayerProfile source,Driver? localDriver)
    {
        var dialog=DrivingDialog("个人资料 · 跨设备同步",out var form);
        dialog.MaxHeight=SystemParameters.WorkArea.Height*0.9;
        dialog.Content=null;
        dialog.Content=new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var avatar=source.Avatar;
        var avatarRow=Row();
        var picture=new ContentControl{Content=AvatarView(avatar)};
        avatarRow.Children.Add(picture);
        var feedback=Text("",13,"#FFC974");
        feedback.TextWrapping=TextWrapping.Wrap;
        Append(avatarRow,ActionBtn("选择图片",()=>{
            var picker=new Microsoft.Win32.OpenFileDialog{Filter="PNG 或 JPEG|*.png;*.jpg;*.jpeg",Title="选择头像"};
            if(picker.ShowDialog(dialog)!=true)return;
            try{avatar=ProfileAvatar.Read(picker.FileName);picture.Content=AvatarView(avatar);}
            catch(Exception){feedback.Text="无法读取图片，请使用 8 MB、2400 万像素以内的 PNG 或 JPEG。";}
        }));
        Append(avatarRow,ActionBtn("恢复默认",()=>{avatar=null;picture.Content=AvatarView(null);}));
        form.Children.Add(avatarRow);
        form.Children.Add(Gap(12));
        form.Children.Add(Text("头像居中裁剪，只上传缩略图。",13,sub));
        form.Children.Add(Gap(14));
        var nickname=Input(form,"昵称 · 最多 24 个字符",24);
        nickname.Text=source.Revision==0?owner.Current!.Name:source.Nickname;
        var options=new List<string>{"只保存昵称与头像，保留服务端档案","移除服务端驾驶档案，保留本机记录"};
        if(localDriver!=null)options.Add("上传已关联档案的名称和训练目标");
        var choice=Selection(form,"同步范围",options,0);
        var detail=Text("服务端  ·  "+Snapshot(source)+"\n本机  ·  "+
            (localDriver==null?"请先关联驾驶档案":localDriver.Name+" · "+localDriver.Goal),14,sub);
        detail.TextWrapping=TextWrapping.Wrap;
        form.Children.Add(detail);
        form.Children.Add(Gap(12));
        form.Children.Add(Text("比赛记录、遥测及设备设置始终留在本机。",13,sub));
        form.Children.Add(feedback);
        form.Children.Add(Gap(14));
        var busy=false;
        FrameworkElement comparison=detail;
        var save=ActionBtn("保存并同步",SaveDraft,true);
        form.Children.Add(save);
        dialog.Closing+=(_,e)=>{if(busy)e.Cancel=true;};
        async void SaveDraft()
        {
            if(busy)return;
            var draft=source with{Nickname=(nickname.Text??"").Trim(),Avatar=avatar};
            if(choice.SelectedIndex==1)draft=draft with{DriverName=null,Goal=null};
            if(choice.SelectedIndex==2 && localDriver!=null)draft=draft with{DriverName=localDriver.Name,Goal=localDriver.Goal};
            if(!draft.Valid()){feedback.Text="请检查昵称和档案，不能留空昵称或使用控制字符。";return;}
            busy=true;
            form.IsEnabled=false;
            try
            {
                if(await owner.PushProfile(draft))
                {
                    busy=false;
                    dialog.Close();
                    accountNote="个人资料已同步";
                    Render();
                    return;
                }
                source=owner.Profile!;
                var conflict=Row();
                conflict.Children.Add(AvatarView(source.Avatar));
                var latest=Text($"其他设备已更新至修订 {source.Revision}\n{source.Nickname} · {Snapshot(source)}",13,sub);
                latest.MaxWidth=300;
                latest.TextWrapping=TextWrapping.Wrap;
                Append(conflict,latest);
                var index=form.Children.IndexOf(comparison);
                form.Children.RemoveAt(index);
                form.Children.Insert(index,conflict);
                comparison=conflict;
                feedback.Text="已保留你的草稿。再次保存会按所选范围覆盖最新资料，关闭窗口可使用服务端版本。";
                Render();
            }
            catch(System.Net.Http.HttpRequestException ex) when(ex.StatusCode==System.Net.HttpStatusCode.Unauthorized)
            {feedback.Text="会话已过期，请关闭窗口并重新登录。";}
            catch(Exception){feedback.Text="同步未确认，草稿仍在本窗口内。请检查连接后重试。";}
            finally{busy=false;form.IsEnabled=true;}
        }
        dialog.ShowDialog();
    }
}
