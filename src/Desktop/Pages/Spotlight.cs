using System.Windows.Controls.Primitives;
namespace GamePilot;
partial class Shell
{
    string? featuredId;
    string? activeFeatured;
    void Featured()
    {
        string? live = games.FirstOrDefault(x=>x.Running)?.Id;
        if (activeFeatured != live) { activeFeatured=live; featuredId=live; }
        var g = games.FirstOrDefault(x=>x.Id==featuredId) ?? games[0];
        featuredId = g.Id;
        body.Children.Add(Spotlight(g,false));
        var favorites = games.Count(x=>prefs.Stars.Contains(x.Id));
        Metrics(("游戏库",games.Count+" 款",()=>{ ClearCatalog(); Go("游戏库"); }),
            ("收藏",favorites+" 款",()=>{ ClearCatalog(favorites:true); Go("游戏库"); }),
            ("今日游玩 · 本机",PlayHistory.Duration(history.Rows.Where(x=>x.Day==Today).Sum(x=>x.Seconds)),()=>Go("数据中心")),
            ("已启用插件",plugins.Count(On)+" 个",()=>Go("插件中心")));
    }

    void GameStats(Game g)
    {
        var rows = history.Rows.Where(r=>r.Id==g.Id).ToArray();
        void Data() => Go("数据中心");
        var total = TotalLabel(g,rows.Sum(x=>x.Seconds)).Split(" · ",2);
        Metrics((total.Length == 2 ? "累计 · "+total[0] : "累计游玩",total[^1],Data),
            ("今日游玩 · 本机",PlayHistory.Duration(rows.Where(x=>x.Day==Today).Sum(x=>x.Seconds)),Data),
            ("游玩次数 · 本机",rows.Select(x=>x.Session).Distinct().Count()+" 次",Data),
            ("占用空间",g.Bytes>0 ? $"{g.Bytes/1073741824d:N1} GiB" : "未知",()=>OpenFolder(g)));
        body.Children.Add(Gap(14));
    }

    void Metrics(params (string Name,string Value,Action Open)[] stats)
    {
        var strip = new UniformGrid { Rows=1 };
        int i=0;
        foreach (var (name,value,open) in stats)
        {
            var group = new StackPanel();
            var label = Text(name,12,sub);
            group.Children.Add(Pair(label,Mono((++i).ToString("00"),lime)));
            group.Children.Add(Gap(5));
            var number = Text(value,20,fg,true);
            number.FontFamily = Face(value,FigureFace);
            number.FontWeight = FontWeights.SemiBold;
            number.Typography.NumeralAlignment = FontNumeralAlignment.Tabular;
            number.ToolTip = value;
            group.Children.Add(new Viewbox { Child=number, StretchDirection=StretchDirection.DownOnly,
                Stretch=Stretch.Uniform, HorizontalAlignment=HorizontalAlignment.Left, Height=28 });
            var b = Button(group,open,card,17,83);
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.ToolTip = name+" · "+value;
            b.Margin = new Thickness(i==1 ? 0 : 8,0,0,0);
            strip.Children.Add(b);
        }
        body.Children.Add(Gap(10));
        body.Children.Add(strip);
    }

    FrameworkElement Spotlight(Game g,bool detail)
    {
        var hero = new Grid { Height=detail ? 242 : 282, ClipToBounds=true, Background=Brush(bg) };
        hero.SizeChanged += (_,e) =>
        {
            if (e.WidthChanged && e.NewSize.Width>0)
                hero.Height = Math.Clamp(Math.Round(e.NewSize.Width * 1240 / 3840),224,detail ? 242 : 282);
        };
        var cover = Cover(g,true);
        hero.Children.Add(cover);
        var fade = Fade(glitch ? "#FF0F0E15" : "#FE071325","#15071325");
        fade.GradientStops.Insert(1,new(Brush(glitch ? "#D60F0E15" : "#DB09192B").Color,.38));
        hero.Children.Add(new Border { CornerRadius=cover.CornerRadius,Background=fade,BorderBrush=Brush(glitch ? "#504049" : "#294768"),BorderThickness=new Thickness(1) });
        var info = new StackPanel { Margin=new Thickness(29,0,72,0),VerticalAlignment=VerticalAlignment.Center };
        var source = g.Local ? "LOCAL" : detail ? "STEAM  /  "+g.Id : "STEAM";
        var tag=Row();
        var badge=Box(Mono("  "+source+"  ",glitch ? bg : lime),glitch ? fg : "#123B47",4,5);
        tag.Children.Add(badge);
        Append(tag,Text(g.Running ? "●  正在运行" : g.LastPlayed>0 ? "最近游玩" : "已安装",13,fg,true),13);
        info.Children.Add(tag);
        info.Children.Add(Gap(10));
        var title = Text(g.Name,g.Name.Length>28 ? 29 : detail ? 37 : 44,fg,true);
        title.ToolTip=g.Name;
        title.FontFamily = Face(g.Name,glitch ? FigureFace : DisplayFace);
        title.FontWeight = FontWeights.Bold;
        title.Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth=1, BlurRadius=6, Opacity=.85 };
        info.Children.Add(title);
        info.Children.Add(Gap(5));
        info.Children.Add(Text(Played(g)+(detail ? "" : "     /     "+TotalLabel(g,history.Rows.Where(x=>x.Id==g.Id).Sum(x=>x.Seconds))),14,"#D5E2EF"));
        info.Children.Add(Gap(detail ? 19 : 27));
        var actions=Row();
        if(!g.Running) actions.Children.Add(ActionBtn("启动游戏",()=>Launch(g),true,"\uE768"));
        if (!detail) Append(actions,ActionBtn("游戏详情",()=>Details(g),g.Running,"\uE946"),g.Running ? 0 : 10);
        if (g.Id=="690790" && CanReport()) Append(actions,ActionBtn("训练报告",Report));
        if (detail) Append(actions,ActionBtn("返回游戏库",ReturnToCatalog));
        Append(actions,Small("\uE8B7","打开游戏目录",()=>OpenFolder(g)));
        Append(actions,Star(g));
        info.Children.Add(actions);
        hero.Children.Add(info);
        var accent = new Border { HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,Width=4,Height=59,Background=Brush(glitch ? "#F43D3F" : lime) };
        hero.Children.Add(accent);
        if(!detail && games.Count>1)
        {
            int index=games.IndexOf(g);
            void Cycle(int delta)
            {
                featuredId=games[(index+delta+games.Count)%games.Count].Id;
                Render();
                EnterPage();
            }
            var controls = Row();
            controls.HorizontalAlignment=HorizontalAlignment.Right;
            controls.VerticalAlignment=VerticalAlignment.Bottom;
            controls.Margin=new Thickness(0,0,17,18);
            controls.Children.Add(Small("\uE76B","上一款",()=>Cycle(-1)));
            Append(controls,Box(Mono($"{index+1:00} / {games.Count:00}",fg),bg,5,9),5);
            Append(controls,Small("\uE76C","下一款",()=>Cycle(1)),5);
            hero.Children.Add(controls);
        }
        return hero;
    }
}
