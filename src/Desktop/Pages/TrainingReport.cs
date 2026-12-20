using GamePilot.Core.Adapters;
using GamePilot.Core.Activity;
using System.Windows.Controls.Primitives;

namespace GamePilot;
partial class Shell
{
    List<TrainingRun> training=[];
    string trainingBack="首页", trainingStatus="";
    string? trainingDriver;
    TrainingRun? trainingRun;
    int trainingLoad;
    bool? advancedMode;
    bool CanReport() => RallyEnabled;
    void Report() => OpenTraining(page=="驾驶中心" && runKey!=null && drivers.Runs.TryGetValue(runKey,out var drive) && drive.Game==RallyBridge.GameId ? drive.Started : null);

    void OpenTraining(long? start)
    {
        if (page!="训练报告") trainingBack=page;
        trainingDriver=null; advancedMode=null;
        Go("训练报告");
        _=LoadTraining(start,true);
    }

    async Task LoadTraining(long? start,bool opened=false)
    {
        var ticket=opened ? Stats?.Generation : null;
        if(ticket.HasValue) Stats?.Attempt(Feature.TrainingRead);
        int id=++trainingLoad;
        string file=Path.Combine(prefs.ReportFolder,"runs.json");
        training=[]; trainingRun=null;
        trainingStatus="正在读取本地训练报告…";
        if (page=="训练报告") Render();
        try
        {
            var data=await Task.Run(()=>TrainingRun.Load(file));
            if (closing || id!=trainingLoad || !RallyEnabled) return;
            training=data;
            trainingRun=data.FirstOrDefault(r=>r.Start==start) ?? data.FirstOrDefault();
            if (start.HasValue && trainingRun?.Start!=start && data.Count>0) notice.Text="未找到指定跑次，显示最新报告";
            trainingStatus=data.Count==0 ? "报告中还没有跑次。" : "";
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException or ArgumentException)
        {
            if (id!=trainingLoad) return;
            if(Stats is {} sdk && sdk.Generation==ticket) sdk.Fail(Feature.TrainingRead,ex is UnauthorizedAccessException ? Failure.Permission : ex is IOException ? Failure.Source : Failure.Format);
            trainingStatus="未能读取 runs.json。请检查报告目录，或等 Rally Pilot 写入完成后重试。";
        }
        if (page=="训练报告" && !closing)
        {
            Render();
            if(Stats is {} sdk && sdk.Generation==ticket && trainingRun!=null && IsVisible && WindowState!=WindowState.Minimized)
                sdk.Success(Feature.TrainingRead);
        }
    }

    static string MeasureText(double? n,string unit="",string format="0.#") =>
        n is double value && double.IsFinite(value) ? value.ToString(format)+unit : "—";
    static string RunCaption(TrainingRun r)
    {
        var t=TimeSpan.FromSeconds(r.Time);
        return $"{DateTimeOffset.FromUnixTimeMilliseconds(r.Start).LocalDateTime:yyyy-MM-dd HH:mm}    ·    {(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds/10:00}    ·    {r.Distance/1000:N2} km"+(r.Complete ? "" : "    ·    未完赛");
    }

    void TrainingPage()
    {
        var tools=Row();
        Append(tools,ActionBtn("刷新报告",()=>{trainingDriver=null; _=LoadTraining(trainingRun?.Start);}));
        Append(tools,ActionBtn("返回"+trainingBack,()=>Go(trainingBack)));
        body.Children.Add(Pair(Text("Rally Pilot    /    DiRT Rally 2.0",15,lime,true),tools));
        body.Children.Add(Gap(14));
        if (training.Count==0)
        {
            Line("训练记录",trainingStatus,ActionBtn("报告目录",()=>OpenSettings(SettingsArea.Games)));
            return;
        }
        var group=new WrapPanel();
        void Filter(string? driver,string label)
        {
            var rows=training.Where(r=>driver==null || r.Driver(drivers)==driver).ToList();
            if (rows.Count==0) return;
            Append(group,ActionBtn($"{label}  {rows.Count}",()=>{
                trainingDriver=driver; trainingRun=rows[0]; advancedMode=null; Render();
            },trainingDriver==driver),5);
        }
        Filter(null,"全部");
        foreach(var d in drivers.Drivers) Filter(d.Id,d.Name);
        Filter(DriverBook.Unknown,"待确认");
        var runs=training.Where(r=>trainingDriver==null || r.Driver(drivers)==trainingDriver).ToList();
        if (runs.Count==0) { trainingDriver=null; runs=training; }
        var run=trainingRun!=null && runs.Contains(trainingRun) ? trainingRun : runs[0];
        var menu=new ContextMenu();
        foreach(var candidate in runs)
        {
            var item=new MenuItem { Header=(candidate.Route+"   "+RunCaption(candidate)).Replace("_","__"),IsChecked=candidate==run };
            item.Click+=(_,_)=>{ trainingRun=candidate; advancedMode=null; screen.ScrollToTop(); Render(); };
            menu.Items.Add(item);
        }
        var select=ActionBtn("选择跑次",()=>menu.IsOpen=true,false,"\uE71C");
        menu.PlacementTarget=select; menu.Placement=PlacementMode.Bottom;
        body.Children.Add(Pair(group,select)); body.Children.Add(Gap(17));
        var owner=run.Driver(drivers);
        bool advanced=advancedMode ?? (owner=="a");
        body.Children.Add(Pair(Text(run.Route,20,fg,true),HudChoices(["主动制动","出弯控制"],advanced ? 1 : 0,i=>{advancedMode=i==1;Render();})));
        body.Children.Add(Text(DriverName(owner)+"    ·    "+RunCaption(run),13,sub));
        var cards=new UniformGrid { Columns=4,Margin=new Thickness(-4,12,-4,0) };
        void Metric(string name,string value)
        {
            var p=new StackPanel();
            p.Children.Add(Text(name,13,sub)); p.Children.Add(Gap(6));
            p.Children.Add(Text(value,19,fg,true));
            var tile=Box(p,card,10,13); tile.Margin=new(4); cards.Children.Add(tile);
        }
        if (advanced)
        {
            Metric("大转向重油门",MeasureText(run.Large," 秒","0.##"));
            Metric("高转大油门",MeasureText(run.High," 秒","0.##"));
            Metric("重油门复盘点",MeasureText(run.PeakPower," m"));
        }
        else
        {
            Metric("主动制动率",run.Eligible>0 ? MeasureText(run.Rate,"%") : "—");
            Metric("制动提前量",MeasureText(run.Lead," m"));
            Metric("松刹速率",MeasureText(run.Release*100," %/s","0"));
        }
        Metric("快速反向修正",MeasureText(run.Counter," 次"));
        body.Children.Add(cards);
        var coaching=TrainingTip(run,advanced);
        if (coaching!=null)
        {
            var tip=Text(coaching,14,lime,true); tip.TextWrapping=TextWrapping.Wrap;
            body.Children.Add(Gap(8)); body.Children.Add(Box(tip,"#293229",8,12));
        }
        var previous=run.Previous(training,drivers);
        var context=string.IsNullOrWhiteSpace(run.Context) ? "未记录车辆与路况" : run.Context;
        var delta=previous==null ? "暂无同玩家、同赛段、同条件的较早完赛记录" :
            $"较上次用时 {run.Time-previous.Time:+0.00;-0.00;0.00} 秒";
        body.Children.Add(Gap(8));
        var comparison=Text(context+"   ·   "+delta,13,sub); comparison.TextWrapping=TextWrapping.Wrap;
        body.Children.Add(comparison);
        if (drivers.Runs.TryGetValue(run.Key,out var drive) && drive.Started==run.Start)
            Section("逐弯复盘","查看本场驾驶分析",()=>{driveGame=drive.Game; driverFilter=null; runKey=drive.Key; Go("驾驶中心");});
        else { body.Children.Add(Gap(18)); body.Children.Add(Text("逐弯复盘",18,fg,true)); body.Children.Add(Gap(10)); }
        TrainingTurns(run,advanced);
    }

    static string? TrainingTip(TrainingRun run,bool advanced)
    {
        if (run.Turns is not { Length:>0 } turns) return null;
        if (advanced)
        {
            var focus=turns.Where(t=>t.Overlap>0).MaxBy(t=>t.Overlap);
            if (focus!=null) return $"优先复盘 {focus.D:N0} m 附近，转向与重油门重叠 {focus.Overlap:0.##} 秒。试着随方向回正逐步加油。";
            if (run.PeakPower is >0) return $"复盘 {run.PeakPower:N0} m 附近，检查加深油门时方向盘是否已经开始回正。";
            return null;
        }
        var target=turns.FirstOrDefault(t=>t.Eligible && t.Kind=="减速较少");
        if (target!=null) return $"重点检查 {target.D:N0} m 弯前的接近速度。下次复跑时提前收油，平稳制动后再转向。";
        return null;
    }

    void TrainingTurns(TrainingRun run,bool advanced)
    {
        var turns=run.Turns ?? [];
        if (turns.Length==0) { body.Children.Add(Text("没有匹配到弯道，本场仅显示汇总。",14,sub)); return; }
        var detail=Text("",14,fg,true);
        detail.TextWrapping=TextWrapping.Wrap;
        var bar=new Grid { Height=32,Margin=new Thickness(8,0,8,0) };
        bar.Children.Add(new Border { Height=3,Background=Brush(dim) });
        var cursor=new Border { Width=3,Height=30,HorizontalAlignment=HorizontalAlignment.Left,Background=Brush(fg),IsHitTestVisible=false };
        var selectedTurn=advanced ? turns.Where(t=>t.Overlap>0).MaxBy(t=>t.Overlap) : turns.FirstOrDefault(t=>t.Eligible && t.Lead==null);
        selectedTurn ??= turns[0];
        double X(TrainingTurn t)=>bar.ActualWidth*Math.Clamp(t.D/Math.Max(1,run.Distance),0,1);
        void Inspect(TrainingTurn t)
        {
            selectedTurn=t;
            cursor.Margin=new Thickness(X(t)-1,0,0,0);
            detail.Text=$"{t.D:N0} m    ·    {t.Kind ?? "未分类"}    ·    "+
                (advanced ? "大转向与重油门重叠 "+MeasureText(t.Overlap," 秒","0.##") : "制动提前 "+MeasureText(t.Lead," m")+"    ·    松刹 "+MeasureText(t.Release*100," %/s","0"));
        }
        var markers=new List<Button>();
        foreach(var t in turns)
        {
            string color=!t.Eligible ? sub : t.Lead!=null ? lime : t.Kind=="减速较少" ? "#FFBD71" : "#80BAFF";
            var marker=Button(Text("●",16,color),()=>Inspect(t),"Transparent",0,26);
            marker.ToolTip=$"{t.D:N0} m · {t.Kind}"; marker.Width=18;
            marker.HorizontalAlignment=HorizontalAlignment.Left;
            bar.Children.Add(marker); markers.Add(marker);
        }
        bar.Children.Add(cursor);
        bar.SizeChanged+=(_,_)=>{
            for(int i=0;i<turns.Length;i++) markers[i].Margin=new Thickness(X(turns[i])-9,0,0,0);
            Inspect(selectedTurn);
        };
        Inspect(selectedTurn);
        body.Children.Add(bar);
        body.Children.Add(Box(detail,card,9,13)); body.Children.Add(Gap(9));
        var note=Text(advanced ? "选择里程点或表格行查看重叠时间。快速反向修正也可能来自连续弯换向。" :
            $"主动制动 {run.Active?.ToString() ?? "—"} / {run.Eligible?.ToString() ?? "—"} 个训练弯。提前量按估计弯心计算，松刹速率按踏板百分点每秒计。",13,sub);
        note.TextWrapping=TextWrapping.Wrap; body.Children.Add(note); body.Children.Add(Gap(8));
        UniformGrid Cells(string[] values,string color)
        {
            var row=new UniformGrid { Rows=1 };
            foreach(var value in values) row.Children.Add(Text(value,13,color));
            return row;
        }
        body.Children.Add(Box(Cells(["弯心 / m","峰值 km/h","弯前 km/h","出弯 km/h","制动峰值","提前量",advanced ? "重叠" : "松刹速率"],sub),card,6,10));
        foreach(var t in turns)
        {
            var row=Cells([MeasureText(t.D),MeasureText(t.Peak),MeasureText(t.Speed),MeasureText(t.Exit),
                MeasureText(t.Brake,"%"),MeasureText(t.Lead," m"),advanced ? MeasureText(t.Overlap," s","0.##") : MeasureText(t.Release*100," %/s","0")],fg);
            var b=Button(row,()=>Inspect(t),bg,10,36);
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.ToolTip=t.Kind;
            body.Children.Add(b);
        }
    }
}
