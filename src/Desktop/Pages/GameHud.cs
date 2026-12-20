using GamePilot.Core.Adapters;
using System.Windows.Controls.Primitives;
namespace GamePilot;

partial class Shell
{
    string? hudGame;
    Game? HudSelection() => hudGame=="" ? null : games.FirstOrDefault(g=>g.Id==hudGame)
        ?? games.FirstOrDefault(g=>g.Running) ?? games.FirstOrDefault(g=>g.Id==selected) ?? games.FirstOrDefault();

    void OpenHud(Game? game)
    {
        hudGame=game?.Id;
        hudGame=HudSelection()?.Id ?? "";
        Go("HUD 管理");
    }

    void HudPicker(Game? game)
    {
        var menu=new ContextMenu();
        void Add(string id,string label)
        {
            var entry=new MenuItem {Header=label.Replace("_","__"),IsChecked=id==(game?.Id ?? "")};
            entry.Click+=(_,_)=>{hudGame=id; screen.ScrollToTop(); Render();};
            menu.Items.Add(entry);
        }
        Add("","通用布局");
        foreach(var g in games.OrderByDescending(x=>x.Running).ThenBy(x=>x.Name))
            Add(g.Id,(g.Running ? "● " : "")+g.Name+"    /    "+HudPlan.Genre(g));
        var select=ActionBtn("切换游戏",()=>menu.IsOpen=true,false,"\uE71C");
        menu.PlacementTarget=select;
        menu.Placement=PlacementMode.Bottom;
        var caption=new StackPanel();
        var title=Text(game?.Name ?? "通用布局",18,fg,true);
        title.ToolTip=title.Text;
        caption.Children.Add(title);
        caption.Children.Add(Gap(5));
        string note=game==null ? "未单独设置的游戏共用这套布局。" :
            HudPlan.Genre(game)+"    /    "+(prefs.For(game.Id).Layout==null ? "跟随通用布局，编辑后只对本游戏生效" : "本游戏独立布局");
        caption.Children.Add(Text(note,13,lime));
        body.Children.Add(Pair(caption,select));
        body.Children.Add(Gap(14));
    }

    void SaveLayout(Game? game,OverlayOptions layout)
    {
        if(game==null) layout.Enabled=prefs.Hud.Enabled;
        var old=game==null ? prefs.Hud : prefs.For(game.Id).Layout;
        bool changed=Stats!=null && System.Text.Json.JsonSerializer.Serialize(old)!=System.Text.Json.JsonSerializer.Serialize(layout);
        if (game==null) prefs.Hud=layout;
        else prefs.For(game.Id).Layout=layout;
        SaveUsagePreference(Feature.HudSave,changed);
        Render();
    }
    static StackPanel HudChoices(string[] labels,int selectedIndex,Action<int> select)
    {
        var row=Row();
        foreach(var i in Enumerable.Range(0,labels.Length))
            Append(row,Button(Text(labels[i],13,i==selectedIndex ? lime : fg,true),()=>select(i),
                i==selectedIndex ? "#31412A" : hover,12,34),6);
        return row;
    }

    bool TelemetryFor(Game? game) => game!=null && (Detect.Rally(game)
        ? RallyEnabled && !prefs.For(game.Id).Off.Contains("Rally")
        : DrivingSource.For(game)!=null && !prefs.For(game.Id).Off.Contains("telemetry"));

    // Keep progress counts only. Never put hidden achievement text in an overlay.
    readonly Dictionary<string,(long Tick,string? Count)> achievementCounts=[];
    readonly HashSet<string> readingAchievements=[];
    string? AchievementCount(Game game)
    {
        if (game.Local || !uint.TryParse(game.Id,out _)) return null;
        bool cached=achievementCounts.TryGetValue(game.Id,out var last);
        if ((!cached || Environment.TickCount64-last.Tick>30000) && readingAchievements.Add(game.Id))
            _=ReadCount(game);
        return last.Count;
    }
    async Task ReadCount(Game game)
    {
        await Task.Yield();
        string? count=null;
        try
        {
            var list=await Task.Run(()=>SteamAchievements.Read(game.Id));
            if (list.Count>0 && list.All(x=>x.Earned.HasValue)) count=$"{list.Count(x=>x.Earned==true)}/{list.Count}";
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Security.SecurityException) { }
        finally { readingAchievements.Remove(game.Id); }
        if (closing) return;
        var changed=achievementCounts.GetValueOrDefault(game.Id).Count!=count;
        achievementCounts[game.Id]=(Environment.TickCount64,count);
        if (!preview && changed && page=="HUD 管理" && HudSelection()?.Id==game.Id) Render();
    }

    List<string> HudModules(Game? game,OverlayOptions layout)
    {
        var enabled=plugins.Where(On).Where(p=>p.Info.Scope=="session").ToList();
        var active=game==null ? enabled.Where(p=>p.Info.GameIds==null).ToList()
            : CapabilityPlan.Resolve(game.Id,enabled,prefs.For(game.Id),DrivingFeed).Ordered;
        bool telemetry=TelemetryFor(game);
        return Widgets.Order(layout).Where(name=>HudPlan.Allows(game,name,telemetry) && (name switch
        {
            "时间" or "时长" => active.Any(p=>p.Info.Id=="Session"),
            "成就" => game!=null && AchievementCount(game)!=null,
            "日期" => active.Any(p=>p.Info.Id=="Calendar"),
            "休息" => active.Any(p=>p.Info.Id=="Break"),
            "其他插件" => active.Any(p=>p.Info.Id!="Session" && !catalog.Contains(p)),
            _ => true
        })).ToList();
    }
}
