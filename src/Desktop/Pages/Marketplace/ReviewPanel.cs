using GamePilot.Core.Marketplace;

namespace GamePilot;
partial class Shell
{
    ReviewBoard? reviews;
    readonly Dictionary<string,CancellationTokenSource> queries=new();

    void InitReviews()
    {
        try{reviews=new(Path.Combine(local,"extensions","policy"));}
        catch(Exception){blockedPlugins.Add("本机审核记录不可用，第三方插件已阻止");}
        if(packages!=null && reviews!=null)packages.Successor=reviews.Successor;
        sessions.AllowLaunch=Allowed;
        foreach(var plugin in plugins.Where(p=>!Allowed(p)))ClearTrust(plugin);
    }

    bool Allowed(Plugin plugin)=>plugin.Proof?.Bundled==true ||
        reviews?.Status(MarketRelease.From(plugin,ReleaseSource.Installed)).Allowed==true;

    void EnforceRevocations()
    {
        foreach(var plugin in plugins.Where(p=>!Allowed(p)))ClearTrust(plugin);
        foreach(var plugin in plugins.Where(p=>!On(p)&&p.Proof?.Bundled==false))
        {
            queries.GetValueOrDefault(plugin.Info.Id)?.Cancel();
            results.Remove(plugin.Info.Id);
        }
        sessions.Sync(games,plugins.Where(On),prefs,DrivingFeed);
        Save();
    }

    void ClearTrust(Plugin plugin)
    {
        var id=plugin.Info.Id;
        prefs.Disabled.Add(id);
        prefs.Trusted.RemoveWhere(t=>t.StartsWith("package-v1:"+id+":",StringComparison.Ordinal));
        sessions.Players.Revoke(id);
        queries.GetValueOrDefault(id)?.Cancel();
        results.Remove(id);
    }
    static string DecisionName(ReviewAction action)=>action switch{
        ReviewAction.Apply=>"申请入驻",ReviewAction.Admit=>"确认入驻",ReviewAction.Decline=>"驳回入驻",
        ReviewAction.Submit=>"提交审核",ReviewAction.Approve=>"通过审核",ReviewAction.Reject=>"驳回版本",
        ReviewAction.RevokeRelease=>"吊销该包",ReviewAction.RevokeKey=>"吊销公钥",_=>throw new ArgumentException()
    };
    string ReviewLabel(MarketRelease r)=>reviews==null?"审核记录不可用":reviews.Status(r).Block??"本机审核通过";

    void ReviewControls(StackPanel panel,MarketRelease r)
    {
        if(r.Proof.Bundled)return;
        panel.Children.Add(Gap(8));
        panel.Children.Add(MarketText(ReviewLabel(r)+"   ·   "+r.Proof.Digest[..12]));
        if(reviews==null)return;
        var status=reviews.Status(r);
        var actions=new WrapPanel();
        void Add(ReviewAction a)
        {
            var b=ActionBtn(DecisionName(a),()=>Decide(r,a),a is ReviewAction.Admit or ReviewAction.Approve);
            if(a is ReviewAction.RevokeKey or ReviewAction.RevokeRelease)
                b.Content=Text(DecisionName(a),14,"#FFAC99",true);
            b.Margin=new Thickness(0,8,8,0);
            actions.Children.Add(b);
        }
        if(status.Developer!=ReviewAction.RevokeKey)
        {
            if(status.Developer is null or ReviewAction.Decline)Add(ReviewAction.Apply);
            if(status.Developer==ReviewAction.Apply){Add(ReviewAction.Admit);Add(ReviewAction.Decline);}
            if(status.Developer==ReviewAction.Admit)
            {
                if(status.Release is null or ReviewAction.Reject)Add(ReviewAction.Submit);
                if(status.Release==ReviewAction.Submit){Add(ReviewAction.Approve);Add(ReviewAction.Reject);}
            }
            if(status.Release!=ReviewAction.RevokeRelease)Add(ReviewAction.RevokeRelease);
            Add(ReviewAction.RevokeKey);
        }
        panel.Children.Add(actions);
    }

    void PreviewReview(string folder,Plugin plugin)
    {
        if(!preview)throw new InvalidOperationException();
        reviews=new(Path.Combine(folder,"test-policy-"+Guid.NewGuid().ToString("N")));
        var r=MarketRelease.From(plugin,ReleaseSource.Archive);
        marketReleases=[r];
        marketDetail=r.Key;
        Go("插件市场");
        if(!HasLabel(body,"申请入驻"))throw new Exception("Missing enrollment");
        foreach(var action in new[]{ReviewAction.Apply,ReviewAction.Admit,ReviewAction.Submit})
            reviews.Decide(r,action,"界面验证");
        Render();
        if(!HasLabel(body,"通过审核")||HasLabel(body,"查看安装计划"))throw new Exception("Review gate");
        var view=new Border{Child=new StackPanel(),Background=Brush(bg),Padding=new Thickness(20)};
        var stack=(StackPanel)view.Child;
        System.Windows.Documents.TextElement.SetFontFamily(view,FontFamily);
        stack.Children.Add(Text("本机审核    /    "+r.Info.Name,18,fg,true));
        stack.Children.Add(Gap(12));
        stack.Children.Add(MarketText(r.Info.Publisher+"   ·   v"+r.Info.PluginVersion));
        stack.Children.Add(MarketText("公钥 SHA-256  "+r.Proof.Fingerprint));
        stack.Children.Add(MarketText("权限 · "+PermissionText(r.Info)));
        ReviewControls(stack,r);
        var size=new Size(740,260);
        view.Measure(size);view.Arrange(new Rect(size));view.UpdateLayout();
        var bitmap=new RenderTargetBitmap(740,260,96,96,PixelFormats.Pbgra32);
        bitmap.Render(view);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var output=File.Create(Path.Combine(folder,"review.png"));
        png.Save(output);
        reviews.Decide(r,ReviewAction.Approve,"界面验证");
        Render();
        if(!HasLabel(body,"查看安装计划"))throw new Exception("Approval");
        reviews.Decide(r,ReviewAction.RevokeKey,"界面验证");
        Render();
        if(HasLabel(body,"查看安装计划")||HasLabel(body,"通过审核"))throw new Exception("Revocation");
    }

    void Decide(MarketRelease r,ReviewAction action)
    {
        if(preview||reviews==null||closing||installing)return;
        var title=DecisionName(action);
        var dialog=new Window{Title="本机审核 · "+title,Owner=this,Width=600,Height=570,Background=Brush(bg),
            FontFamily=FontFamily,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new StackPanel{Margin=new Thickness(24)};
        dialog.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        panel.Children.Add(Text(title,20,fg,true));
        panel.Children.Add(Gap(12));
        panel.Children.Add(MarketText($"{r.Info.Publisher}   /   {r.Info.Id}   v{r.Info.PluginVersion}"));
        panel.Children.Add(MarketText("公钥 SHA-256  "+r.Proof.Fingerprint));
        panel.Children.Add(MarketText("内容 SHA-256  "+r.Proof.Digest));
        panel.Children.Add(MarketText("权限 · "+PermissionText(r.Info)));
        panel.Children.Add(MarketText("依赖 · "+string.Join("、",(r.Info.Dependencies??[]).Select(d=>d.Id+" ["+d.MinVersion+", "+d.MaxVersionExclusive+")").DefaultIfEmpty("无"))));
        panel.Children.Add(Gap(12));
        panel.Children.Add(CompareText(action switch{
            ReviewAction.RevokeKey=>"永久阻止此公钥签发的所有版本，停止相关插件。此操作不可撤回。",
            ReviewAction.RevokeRelease=>"永久阻止此公钥签发的该份内容，停止对应插件。此操作不可撤回。",
            ReviewAction.Admit=>"请通过独立渠道核对作者名称及完整公钥指纹。仅在本机登记。",
            ReviewAction.Approve=>"请先核对来源、权限、依赖和测试结果。批准仅适用于该份内容，仍需单独启用。",
            _=>"仅记录在本机，不向外部发送。"
        }));
        var reason=new TextBox{MaxLength=240,Padding=new(8),Margin=new(0,8,0,16),TextWrapping=TextWrapping.Wrap};
        panel.Children.Add(Gap(16));
        panel.Children.Add(Text("操作依据或驳回理由（2 至 240 字）",13,sub));
        panel.Children.Add(reason);
        var buttons=Row();
        buttons.Children.Add(ActionBtn("取消",()=>dialog.DialogResult=false));
        var confirm=ActionBtn(title,()=>dialog.DialogResult=true,true);
        confirm.IsEnabled=false;
        reason.TextChanged+=(_,_)=>confirm.IsEnabled=reason.Text.Trim().Length>=2;
        Append(buttons,confirm);
        panel.Children.Add(buttons);
        if(dialog.ShowDialog()!=true||closing)return;
        try
        {
            reviews.Decide(r,action,reason.Text);
            if(action is ReviewAction.RevokeKey or ReviewAction.RevokeRelease)
            {
                EnforceRevocations();
            }
            Render();
            notice.Text=title+" · 已记入本机审核记录";
        }
        catch(Exception e){Error("审核操作未完成",e);}
    }
}
