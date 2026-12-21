using GamePilot.Core.Marketplace;
namespace GamePilot;

partial class Shell
{
    PluginStore? packages;
    bool installing;

    void InitPluginStore()
    {
        if(preview)return;
        try
        {
            packages=new(Path.Combine(local,"extensions"),plugins,blockedPlugins.Add);
            plugins.AddRange(packages.Installed);
            sessions.FirstResponse+=(plugin,ok)=>{
                if(!Dispatcher.HasShutdownStarted)Dispatcher.InvokeAsync(()=>FirstPluginResponse(plugin,ok));
            };
        }
        catch(Exception e){blockedPlugins.Add("用户插件目录无法加载 · "+e.Message);}
    }

    List<Plugin> ExternalPlugins()=>plugins.Where(p=>!packages!.Managed(p.Info.Id)).ToList();

    void ChangePackages(Action<List<Plugin>> change,IEnumerable<string> ids)
    {
        var affected=ids.ToArray();
        var external=ExternalPlugins();
        change(external);
        marketLoaded=false;
        ResetMarket();
        foreach(var id in affected)
        {
            prefs.Disabled.Add(id);
            prefs.Trusted.RemoveWhere(k=>k.StartsWith("package-v1:"+id+":",StringComparison.Ordinal));
            sessions.Players.Revoke(id);
            results.Remove(id);
        }
        plugins.Clear();
        plugins.AddRange(external);
        plugins.AddRange(packages!.Installed);
        Save();
        sessions.Sync(games,plugins.Where(On),prefs,DrivingFeed);
        lastStrip="";
        Render();
    }

    async void FirstPluginResponse(Plugin plugin,bool ok)
    {
        if(packages==null || closing || !packages.Pending(plugin))return;
        try
        {
            while((busy || installing) && !closing)await Task.Delay(150);
            if(closing || !packages.Pending(plugin))return;
            var id=plugin.Info.Id;
            if(ok){packages.FirstResult(plugin,true,ExternalPlugins());return;}
            var group=packages.Group(id);
            ChangePackages(external=>packages.FirstResult(plugin,false,external),group);
            notice.Text=id+" 首次运行失败，已撤销安装批次 · "+string.Join("、",group);
        }
        catch(Exception e)
        {
            if(!ok)
            {
                prefs.Disabled.Add(plugin.Info.Id);
                sessions.Players.Revoke(plugin.Info.Id);
                Save();
                sessions.Sync(games,plugins.Where(On),prefs,DrivingFeed);
            }
            notice.Text="插件状态更新失败 · "+e.Message;
        }
    }

    void PackageControls(StackPanel block,Plugin p)
    {
        var id=p.Info.Id;
        if(PluginDependencies.Problem(p,plugins,prefs) is {} issue)
            block.Children.Add(Text(issue,13,"#FFC974"));
        if(p.Info.Dependencies is {Length:>0} deps)
            block.Children.Add(CompareText("依赖 · "+string.Join("、",deps.Select(d=>$"{d.Id} [{d.MinVersion}, {d.MaxVersionExclusive})"))));
        if(packages?.Managed(id)!=true)return;
        var actions=Row();
        if(packages.Pending(p))actions.Children.Add(Text("等待首次运行验证",13,sub));
        if(packages.CanRevert(id))Append(actions,ActionBtn("回滚上一版",()=>PackageChange(id,true)));
        Append(actions,ActionBtn("卸载",()=>PackageChange(id,false)));
        block.Children.Add(Gap(10));
        block.Children.Add(actions);
    }

    void PackageChange(string id,bool rollback)
    {
        if(packages==null || installing || busy || closing)return;
        var ids=rollback?packages.Group(id):[id];
        var title=rollback?"撤销这批安装":"卸载插件";
        var detail=rollback?"将恢复升级前的版本，并移除这批新增的插件。":"只移除托管的插件，保留玩家偏好。";
        if(MessageBox.Show(this,detail+"\n"+string.Join("、",ids)+"\n确认后需重新启用。",title,
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try
        {
            ChangePackages(external=>{
                if(rollback)packages.Restore(id,external);else packages.Remove(id,external);
            },ids);
            notice.Text=title+"完成";
        }
        catch(Exception e){Error("未能完成"+title,e);}
    }

    void InstallPackages()
    {
        if(preview || installing || busy || closing)return;
        if(packages==null){notice.Text="用户插件目录不可用";return;}
        var picker=new Microsoft.Win32.OpenFileDialog{Title="选择本地插件及依赖",Filter="GamePilot 插件包|*.gppkg",Multiselect=true};
        if(picker.ShowDialog(this)!=true)return;
        InstallSelection(picker.FileNames);
    }

    async void InstallSelection(string[] files,MarketRelease? offer=null)
    {
        if(preview||installing||busy||closing||packages==null){notice.Text="安装服务暂不可用";return;}
        if(files.Length>16){notice.Text="一次最多选择 16 个包";return;}
        installing=true;
        var batch=new List<StagedPlugin>();
        try
        {
            if(offer!=null)
            {
                var access=await marketAccess.CheckAsync(offer.Offer,token.Token);
                if(access.State is not (AccessState.Free or AccessState.Owned) ||
                    (offer.PaidSku!=null && access.State!=AccessState.Owned) || access.Expires<=DateTimeOffset.UtcNow)
                    throw new InvalidOperationException("暂无有效授权");
                batch.Add(await offlineMarket.StageAsync(offer,packages.Scratch,token.Token));
                if(closing)return;
            }
            foreach(var file in files)
            {
                notice.Text=$"正在验证 {batch.Count+1}/{files.Length} · {Path.GetFileName(file)}";
                batch.Add(await Task.Run(()=>PluginArchive.Stage(file,packages.Scratch)));
                if(closing)return;
            }
            foreach(var item in batch)
                if(!Allowed(item.Plugin))throw new InvalidDataException(item.Plugin.Info.Id+" 尚未获准。请先在插件市场导入包，并在详情的版本历史中完成本机审核。");
            packages.Review(batch,ExternalPlugins());
            if(!ConfirmPackages(batch)){notice.Text="已取消安装";return;}
            if(closing||busy){notice.Text="正在刷新，请稍后重试";return;}
            ChangePackages(external=>packages.Install(batch,external),batch.Select(x=>x.Plugin.Info.Id));
            domain=null;pluginSearch="";pluginStatus=0;
            Go("插件中心");
            notice.Text="安装完成 · 请核对来源，先启用依赖，再启用插件";
        }
        catch(Exception e){if(!closing)Error("插件安装未完成",e);}
        finally
        {
            installing=false;
            foreach(var item in batch)
                try{item.Dispose();}catch(Exception){notice.Text="暂存目录清理失败";}
        }
    }

    bool ConfirmPackages(List<StagedPlugin> batch)
    {
        var dialog=new Window{Owner=this,Title="本地插件 · 确认安装计划",Width=620,Height=580,
            Background=Brush(bg),FontFamily=FontFamily,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        dialog.Content=ReviewView(batch,value=>dialog.DialogResult=value);
        return dialog.ShowDialog()==true;
    }

    internal void PreviewPackage(string folder,string file)
    {
        if(!preview)throw new InvalidOperationException();
        Directory.CreateDirectory(folder);
        using var staged=PluginArchive.Stage(file,Path.Combine(folder,"staging"));
        PluginDependencies.Validate(plugins.Append(staged.Plugin).ToList());
        var view=ReviewView([staged],_=>{});
        var size=new Size(610,545);
        view.Measure(size);view.Arrange(new Rect(size));view.UpdateLayout();
        var bitmap=new RenderTargetBitmap(610,545,96,96,PixelFormats.Pbgra32);
        bitmap.Render(view);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=File.Create(Path.Combine(folder,"package.png"));
        png.Save(stream);
        PreviewReview(folder,staged.Plugin);
    }

    DockPanel ReviewView(List<StagedPlugin> batch,Action<bool> finish)
    {
        var panel=new StackPanel{Margin=new(20)};
        var dock=new DockPanel{Background=Brush(bg)};
        System.Windows.Documents.TextElement.SetFontFamily(dock,FontFamily);
        var controls=new StackPanel{Margin=new(20,8,20,16)};
        var accept=new CheckBox{Content="已核对发布者指纹，了解本批变更。安装后不会自动运行。",Foreground=Brush(fg)};
        var confirm=ActionBtn("确认安装 "+batch.Count+" 个插件",()=>finish(true),true);
        confirm.IsEnabled=false;
        accept.Checked+=(_,_)=>confirm.IsEnabled=true;
        accept.Unchecked+=(_,_)=>confirm.IsEnabled=false;
        controls.Children.Add(accept);controls.Children.Add(Gap(12));controls.Children.Add(confirm);
        controls.Children.Add(ActionBtn("取消",()=>finish(false)));
        DockPanel.SetDock(controls,Dock.Bottom);
        dock.Children.Add(controls);
        dock.Children.Add(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        panel.Children.Add(Text("核对插件与权限",20,fg,true));panel.Children.Add(Gap(12));
        void Detail(string value)
        {
            var text=Text(value,14,sub);
            text.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(text);panel.Children.Add(Gap(7));
        }
        Detail("签名、宿主兼容性和依赖检查通过。发布者名称为自述，请通过独立渠道比对指纹。首次运行失败将撤销同批安装。");
        foreach(var item in batch)
        {
            var p=item.Plugin;var m=p.Info;
            var old=plugins.FirstOrDefault(x=>x.Info.Id==m.Id);
            var action=old==null?"安装":"升级 "+old.Info.PluginVersion+" →";
            panel.Children.Add(CompareText($"{action} {m.PluginVersion} · {m.Name} ({m.Id})"));
            Detail($"{m.Publisher} · {item.Size/1048576.0:N2} MiB · API {m.Api} · 宿主 [{m.MinHost}, {m.MaxHostExclusive})");
            Detail("公钥 SHA-256");
            var fingerprint=new TextBox{Text=p.Proof!.Fingerprint,IsReadOnly=true,BorderThickness=new(0),Background=Brush(side),
                Foreground=Brush(fg),FontFamily=new FontFamily("Consolas"),FontSize=13,Padding=new(8),TextWrapping=TextWrapping.Wrap};
            panel.Children.Add(fingerprint);panel.Children.Add(Gap(8));
            Detail("权限  "+PermissionText(m));
            if(old!=null)Detail("新增权限  "+string.Join("、",m.Permissions!.Except(old.Info.Permissions!).DefaultIfEmpty("无")));
            foreach(var dep in m.Dependencies??[])Detail($"依赖  {dep.Id} [{dep.MinVersion}, {dep.MaxVersionExclusive})");
            panel.Children.Add(Gap(14));
        }
        return dock;
    }
}
