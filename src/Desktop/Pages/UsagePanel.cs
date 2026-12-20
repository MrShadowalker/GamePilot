global using GamePilot.Core.Analytics;
using GamePilot.Core.Adapters;
namespace GamePilot;

partial class Shell
{
    Usage? usage;
    Usage? Stats=>usage is { Enabled:true } && !closing ? usage : null;
    bool usageBusy,usageDemo;
    static string FailureLabel(Failure value)
    {
        var labels=new List<string>();
        foreach(var code in Enum.GetValues<Failure>())
            if(code!=Failure.None && value.HasFlag(code))
                labels.Add(code switch {
                    Failure.Permission=>"权限不足",Failure.Timeout=>"超时",Failure.Format=>"格式异常",
                    Failure.Source=>"来源不可用",Failure.Storage=>"存储异常",_=>"其他错误"
                });
        return string.Join("、",labels);
    }
    int usageWindow=7, usageRead;
    UsageDay[] usageDays=[];
    readonly VisibilityInterval hudTime=new();
    readonly Dictionary<string,long> launches=[];
    static readonly (Feature Feature,string Title)[] UsageLabels=[
        (Feature.LibraryLaunch,"从游戏库启动"),(Feature.GuideRead,"阅读本地攻略"),
        (Feature.HudSave,"保存 HUD 布局"),(Feature.HudVisible,"游戏内 HUD"),
        (Feature.PluginEnable,"启用插件"),(Feature.CaptureReady,"采集入档"),
        (Feature.TrainingRead,"查看训练报告"),(Feature.BackupManual,"手动备份")
    ];

    async Task ChangeUsage(bool enable)
    {
        if(usage==null || preview || usageBusy) return;
        EndLab();
        usageBusy=true;
        usageRead++;
        usageDays=[];
        launches.Clear();
        observedRallyStart=null;
        hudTime.Sample(0,Environment.TickCount64);
        var change=usage.ResetAsync(enable);
        Render();
        await change;
        usageBusy=false;
        UsageContext();
        if(!closing && page=="设置" && settingsArea==SettingsArea.Privacy) Render();
    }

    async Task ReadUsage()
    {
        if(Stats is not {} sdk || usageBusy) return;
        int read=++usageRead;
        var days=await sdk.ReadAsync();
        if(read!=usageRead || closing) return;
        usageDays=days;
        if(page=="设置" && settingsArea==SettingsArea.Privacy) Render();
    }

    void UsagePanel()
    {
        SettingsHeading("隐私与使用统计");
        bool demo=preview && usageDemo;
        var toggle=Switch(demo || Stats!=null,()=>_=ChangeUsage(Stats==null));
        toggle.IsEnabled=!usageBusy && usage!=null && !preview;
        Setting("仅在本机统计使用情况","默认关闭。开启后按 UTC 日期记录功能是否适用、尝试、成功及错误类别。关闭会清空本机统计，不影响游戏时长、训练记录和插件。",toggle);
        var info=Text("本地统计不联网、不生成设备标识，不记录游戏名、账号、路径或驾驶数据。最多保留 30 个自然日，启动、读写时清理。统计不随备份迁移。",13,sub);
        info.TextWrapping=TextWrapping.Wrap;
        body.Children.Add(info);
        if(usageBusy) { SettingsHeading("正在更新本地统计…"); return; }
        if(usage?.Failed==true)
            Setting("统计存储异常 · 已暂停记录","记录可能不完整，或关闭与清除未能持久化。请检查目录权限后重试。",ActionBtn("重试关闭并清除",()=>_=ChangeUsage(false)));
        if(!demo && Stats==null) return;
        if(labAvailable && !preview) LabControls();
        SettingsHeading(demo?"本机使用概览  ·  模拟数据":"本机使用概览");
        var tools=Row();
        foreach(int n in new[]{1,7,30})
            Append(tools,ActionBtn(n==1?"今天":$"近 {n} 天",()=>{usageWindow=n;Render();},usageWindow==n));
        Append(tools,ActionBtn("刷新",()=>_=ReadUsage()));
        var clear=ActionBtn("清空统计",()=>{
            if(MessageBox.Show(this,"清空本机使用统计？清空后仍将继续统计。","清空统计",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
                _=ChangeUsage(true);
        });
        body.Children.Add(Pair(tools,clear));
        var first=DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1-usageWindow);
        var days=demo ? new[]{new UsageDay(DateOnly.FromDateTime(DateTime.UtcNow),[
            new("guide.read",true,true,true,Failure.None), new("hud.visible",true,true,true,Failure.None),
            new("library.launch",true,true,false,Failure.Timeout)])} : usageDays.Where(d=>d.Day>=first).ToArray();
        static bool Auto(UsageItem item)=>item.Key is "hud.visible" or "capture.ready";
        int Active(Func<UsageItem,bool> include)=>days.Count(d=>d.Items.Any(i=>i.Succeeded && include(i)));
        SettingsHeading($"有效使用 {Active(_=>true)} 天    /    主动完成 {Active(i=>!Auto(i))} 天    /    自动辅助 {Active(Auto)} 天");
        body.Children.Add(Text("同一天重复操作只计一次，主动与自动可能重叠。启动和托盘待机不计入。",13,sub));
        body.Children.Add(Gap(12));
        foreach(var (feature,label) in UsageLabels)
        {
            var rows=days.SelectMany(d=>d.Items).Where(i=>i.Key==Usage.Key(feature)).ToArray();
            var result=Text($"成功 {rows.Count(i=>i.Succeeded)} 天     尝试 {rows.Count(i=>i.Attempted)} 天     失败 {rows.Count(i=>i.Failures!=0)} 天",14,rows.Any(i=>i.Succeeded)?lime:sub);
            result.ToolTip=Usage.Key(feature)+"   ·   记录适用 "+rows.Length+" 天";
            body.Children.Add(Pair(Text(label,14,fg),result));
            body.Children.Add(Gap(9));
        }
        SettingsHeading("每日记录预览");
        if(days.Length==0) body.Children.Add(Text("这段时间暂无使用记录。",14,sub));
        foreach(var day in days)
        {
            string Description(UsageItem item)=>UsageLabels.First(x=>Usage.Key(x.Feature)==item.Key).Title+" · "+
                (item.Succeeded?"成功":item.Attempted?"尝试":"适用")+(item.Failures==0?"":" / "+FailureLabel(item.Failures));
            var row=Text(day.Day.ToString("yyyy-MM-dd")+"    "+string.Join("　",day.Items.Select(Description)),13,sub);
            row.TextWrapping=TextWrapping.Wrap;
            body.Children.Add(row);
            body.Children.Add(Gap(10));
        }
    }

    void UsageContext()
    {
        if(Stats is not {} sdk) return;
        sdk.Eligible(Feature.BackupManual);
        sdk.Eligible(Feature.HudSave);
        if(games.Any(g=>g.Local || uint.TryParse(g.Id,out _))) sdk.Eligible(Feature.LibraryLaunch);
        if(GuideBook.AppIds.Intersect(games.Select(g=>g.Id)).Any()) sdk.Eligible(Feature.GuideRead);
        if(plugins.Any(p=>!On(p))) sdk.Eligible(Feature.PluginEnable);
        if(RallyEnabled && drivers.Runs.Values.Any(r=>r.Game==RallyBridge.GameId)) sdk.Eligible(Feature.TrainingRead);
        if(games.Any(g=>g.Running && (DrivingSource.For(g)!=null || Detect.Rally(g)))) sdk.Eligible(Feature.CaptureReady);
        ObserveRallySession();
    }

    void ObserveRallySession()
    {
        if(Stats!=null && RallyEnabled && games.Any(g=>g.Running && Detect.Rally(g) && !prefs.For(g.Id).Off.Contains("Rally")))
            observedRallyStart??=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    void LaunchResults()
    {
        if(Stats is not {} sdk || launches.Count==0) return;
        foreach(var (id,start) in launches.ToArray())
        {
            if(Environment.TickCount64-start>120000) sdk.Fail(Feature.LibraryLaunch,Failure.Timeout);
            else if(games.Any(g=>g.Id==id && g.Running)) sdk.Success(Feature.LibraryLaunch);
            else continue;
            launches.Remove(id);
        }
    }

    void SaveUsagePreference(Feature feature,bool changed=true)
    {
        if(Stats is not {} sdk || !changed) { Save(); return; }
        try { store!.Save(prefs); sdk.Success(feature); }
        catch(Exception e) { sdk.Fail(feature,Failure.Storage); Error("未能保存偏好设置",e); }
    }
}
