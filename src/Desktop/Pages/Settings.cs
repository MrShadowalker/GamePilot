namespace GamePilot;
partial class Shell
{
    enum SettingsArea { General, Appearance, Games, Storage, Updates }
    SettingsArea settingsArea;
    static readonly (SettingsArea Area,string Name,string Icon)[] SettingsSections =
    [
        (SettingsArea.General,"常规","\uE713"),
        (SettingsArea.Appearance,"外观","\uE790"),
        (SettingsArea.Games,"游戏与插件","\uE7FC"),
        (SettingsArea.Storage,"数据与存储","\uE7B8"),
        (SettingsArea.Updates,"软件更新","\uE895")
    ];

    void OpenSettings(SettingsArea area)
    {
        bool animate = page=="设置" && area!=settingsArea;
        settingsArea=area;
        Go("设置");
        if (animate) EnterPage();
    }

    void Settings()
    {
        var tabs = new System.Windows.Controls.Primitives.UniformGrid { Rows=1 };
        foreach (var (area,name,icon) in SettingsSections)
        {
            bool active = area==settingsArea;
            var label=Row();
            label.Children.Add(Glyph(icon,active ? lime : sub,15));
            Append(label,Text(name,14,active ? lime : fg,active),7);
            if (area==SettingsArea.Updates && release!=null) Append(label,Text("●",9,lime),4);
            var tab=Button(label,()=>OpenSettings(area),active ? "#293229" : side,2,43);
            System.Windows.Automation.AutomationProperties.SetName(tab,name+(active ? "，当前分类" : ""));
            var item=new StackPanel();
            item.Children.Add(tab);
            item.Children.Add(new Border { Height=2,Background=Brush(active ? lime : dim) });
            tabs.Children.Add(item);
        }
        body.Children.Add(tabs);
        switch(settingsArea)
        {
            case SettingsArea.General:
                SettingsHeading("窗口与后台");
                Setting("关闭窗口时",prefs.Tray ? "保留在系统托盘，游戏识别和已启动的采集可继续运行。" : "退出程序，同时停止托管的采集。",
                    ActionBtn(prefs.Tray ? "改为退出程序" : "改为保留在托盘",()=>{ prefs.Tray=!prefs.Tray; Save(); Render(); }));
                SettingsHeading("关于 GamePilot");
                Setting("GamePilot  v"+ReleaseFeed.Current,"Windows x64  ·  "+(prefs.PreviewChannel ? "测试通道" : "正式通道"),
                    ActionBtn(release==null ? "查看更新" : "发现新版本",()=>OpenSettings(SettingsArea.Updates)));
                Setting("退出程序","退出后将停止游戏识别、HUD 和托管的采集。",ActionBtn("退出 GamePilot",Quit));
                break;
            case SettingsArea.Appearance:
                SettingsHeading("界面主题");
                body.Children.Add(ThemeButtons());
                body.Children.Add(Gap(10));
                body.Children.Add(Text("点击预览即可应用。游戏内 HUD 和插件配色保持不变。",13,sub));
                SettingsHeading("动态效果");
                Setting("减少动态效果",prefs.ReduceMotion ? "已关闭切页和封面动画。" : "跟随 Windows 的动画设置。",
                    Switch(prefs.ReduceMotion,()=>{ prefs.ReduceMotion=!prefs.ReduceMotion; Save(); Render(); }));
                break;
            case SettingsArea.Games:
                SettingsHeading("游戏库与时长统计");
                Setting("自动识别游戏","识别运行中的游戏并统计本机时长。关闭会停止会话插件和 HUD。",
                    Switch(prefs.Detect,()=>{ prefs.Detect=!prefs.Detect; Save(); SyncLive(); Render(); }));
                Setting("Steam 游戏库",string.IsNullOrEmpty(Library.Steam) ? "未检测到 Steam" : Library.Steam,ActionBtn("重新扫描",()=>_ = Refresh()));
                SettingsHeading("插件与训练报告");
                Setting("插件目录","安装新插件后请重新启动 GamePilot。",ActionBtn("打开目录",()=>Open(Path.Combine(home,"plugins"))));
                ReportFolderSetting();
                break;
            case SettingsArea.Storage:
                SettingsHeading("个人数据");
                Setting("本地数据目录",local,ActionBtn("打开目录",()=>Open(local)));
                StoragePanel();
                break;
            case SettingsArea.Updates:
                SettingsHeading("版本与下载");
                Maintenance();
                break;
        }
    }

    void SettingsHeading(string title)
    {
        body.Children.Add(Gap(22));
        body.Children.Add(Text(title,17,fg,true));
        body.Children.Add(Gap(11));
    }

    static Button Switch(bool on,Action change)
    {
        var row=Row();
        row.Children.Add(Text(on ? "已开启" : "已关闭",13,on ? lime : sub));
        var knob=new Border { Background=Brush(on ? bg : fg),Width=14,Height=14,CornerRadius=new(7),
            HorizontalAlignment=on ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        Append(row,new Border { Background=Brush(on ? lime : "#51647B"),CornerRadius=new(11),Padding=new Thickness(3),Width=36,Child=knob });
        return Button(row,change,card,6,36);
    }

    void Setting(string label,string info,Button action)
    {
        var stack=new StackPanel();
        stack.Children.Add(Text(label,15,fg,true));
        stack.Children.Add(Gap(5));
        var detail=Text(info,13,sub);
        detail.TextWrapping=TextWrapping.Wrap;
        detail.ToolTip=info;
        stack.Children.Add(detail);
        action.Margin=new Thickness(18,0,0,0);
        if (string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(action)) && action.Content is StackPanel content && content.Children.Count>0 && content.Children[0] is TextBlock state)
            System.Windows.Automation.AutomationProperties.SetName(action,label+" "+state.Text);
        body.Children.Add(Box(Pair(stack,action),card,10,16));
        body.Children.Add(Gap(6));
    }

    static FrameworkElement ThemePreview(bool art)
    {
        var panel = new StackPanel();
        string accent = art ? "#F43D3F" : "#56EBDD";
        var preview = new Grid { Height=126,ClipToBounds=true,Background=Fade(art ? "#0F0E15" : "#081329",art ? "#46202B" : "#15485E",15) };
        var bands = new StackPanel { HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,
            RenderTransform=new SkewTransform(-26,art ? -6 : 0),Margin=new Thickness(0,0,-15,0) };
        foreach (string c in art ? new[]{accent,"#F3EDE2","#659DE9"} : new[]{accent,"#28B6D8","#597CFF"})
        {
            bands.Children.Add(new Border {Width=119-bands.Children.Count*14,Height=art ? 15 : 19,Background=Brush(c),
                Margin=new Thickness(0,0,0,6),HorizontalAlignment=HorizontalAlignment.Right});
        }
        preview.Children.Add(bands);
        var title = new StackPanel { Margin=new Thickness(18,0,0,0),VerticalAlignment=VerticalAlignment.Center };
        title.Children.Add(Mono(art ? "//  GLITCH" : "//  AURORA",art ? "#FF797F" : accent));
        title.Children.Add(Gap(6));
        var word=Text(art ? "GAMEPILOT" : "GamePilot",art ? 31 : 26,art ? "#F3EDE2" : "#F0F7FF",!art);
        word.FontFamily=art ? PosterFace : DisplayFace;
        title.Children.Add(word);
        title.Children.Add(Gap(10));
        var swatches=Row();
        foreach(string c in art ? new[]{"#F3EDE2","#F43D3F","#659DE9"} : new[]{"#F0F7FF","#56EBDD","#597CFF"})
            swatches.Children.Add(new Border { Background=Brush(c),Width=21,Height=4,Margin=new Thickness(0,0,4,0) });
        title.Children.Add(swatches);
        preview.Children.Add(title);
        panel.Children.Add(preview);
        var caption=Pair(Text(art ? "故障艺术" : "极光科技",15,fg,true),Text(art==glitch ? "当前主题" : "应用",13,art==glitch ? lime : sub));
        caption.Margin=new Thickness(15,12,15,12);
        panel.Children.Add(caption);
        return new Border { BorderThickness=new Thickness(2),BorderBrush=Brush(art==glitch ? lime : dim),Child=panel };
    }

    void ReportFolderSetting()
    {
        Setting("Rally Pilot 训练报告目录", prefs.ReportFolder, ActionBtn("选择目录", () =>
        {
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择包含 runs.json 的报告目录" };
            if (picker.ShowDialog(this) == true)
            {
                if (!File.Exists(Path.Combine(picker.FolderName, "runs.json"))) { notice.Text = "此目录缺少 runs.json"; return; }
                prefs.ReportFolder = picker.FolderName; pulse = new("等待心跳"); Save(); _ = Refresh();
            }
        }));
    }
}
