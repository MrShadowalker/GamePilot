using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Controls.Primitives;
namespace GamePilot;
partial class Shell
{
    static TextBlock Text(string s, double size = 14, string color = fg, bool bold = false, double indent = 0) => new()
    {
        Text = s,
        FontSize = size == 12 ? 12.5 : size,
        FontFamily = Face(s,size >= 18 ? DisplayFace : ReadingFace),
        Foreground = Brush(color),
        FontWeight = bold ? (size >= 18 ? FontWeights.Bold : FontWeights.SemiBold) : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(indent, 0, 0, 0),
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    static StackPanel Row() => new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    static Border Gap(double h) => new() { Height = h };
    static Border Box(UIElement child, string color = card, double radius = 12, double pad = 0) => new() { Background = Brush(color), CornerRadius = new(glitch ? Math.Min(radius,6) : radius), Padding = new(pad), Child = child };
    static void DockTop(DockPanel p, UIElement child) { DockPanel.SetDock(child, Dock.Top); p.Children.Add(child); }
    static void Bottom(DockPanel p, UIElement child) { DockPanel.SetDock(child, Dock.Bottom); p.Children.Add(child); }
    static DockPanel Pair(UIElement left, UIElement right) { var d = new DockPanel(); DockPanel.SetDock(right, Dock.Right); d.Children.Add(right); d.Children.Add(left); return d; }
    static TextBlock Glyph(string code, string c = fg, double size = 16) { var t = Text(code, size, c); t.FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"); return t; }
    const string TileMarkup = """
 <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
 <Border Name="tile" BorderBrush="Transparent" BorderThickness="1" CornerRadius="8" Background="{TemplateBinding Background}" Padding="{TemplateBinding Padding}">
 <ContentPresenter VerticalAlignment="Center" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}"/></Border>
 <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="tile" Property="BorderBrush" Value="#88E9FCFF"/></Trigger>
 <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="tile" Property="BorderBrush" Value="#FFF6EA"/></Trigger>
 <Trigger Property="IsPressed" Value="True"><Setter TargetName="tile" Property="Opacity" Value="0.55"/></Trigger>
 <Trigger Property="IsEnabled" Value="False"><Setter TargetName="tile" Property="Opacity" Value="0.55"/></Trigger></ControlTemplate.Triggers></ControlTemplate>
 """;
    static readonly ControlTemplate TileStyle = (ControlTemplate)XamlReader.Parse(TileMarkup);
    static readonly ControlTemplate SharpStyle = (ControlTemplate)XamlReader.Parse(TileMarkup.Replace("CornerRadius=\"8\"","CornerRadius=\"5\""));
    static Button Button(UIElement content, Action click, string color = hover, double pad = 15, double height = 38)
    {
        var b = new Button { Content = content, Template = glitch ? SharpStyle : TileStyle, Background = Brush(color), Padding = new Thickness(pad, 0, pad, 0), Cursor = Cursors.Hand, Height = height, HorizontalContentAlignment = HorizontalAlignment.Center };
        b.Click += (_, _) => click(); return b;
    }
    static Button ActionBtn(string label, Action click, bool accent = false, string? icon = null)
    {
        var r = Row(); var c = accent ? bg : fg;
        if (icon != null) r.Children.Add(Glyph(icon, c, 14)); r.Children.Add(Text(label, 13, c, true, icon == null ? 0 : 8));
        return Button(r, click, accent ? (glitch ? "#F43D3F" : lime) : hover);
    }
    static Button Small(string glyph, string tip, Action click, bool bright = false)
    {
        var b = Button(Glyph(glyph, bright ? lime : fg), click, hover, 10, 36); b.ToolTip = tip; System.Windows.Automation.AutomationProperties.SetName(b, tip); return b;
    }
    static void Append(Panel p, FrameworkElement item, double before = 10)
    {
        item.Margin = new Thickness(before, 0, 0, 0); p.Children.Add(item);
    }
    void Render()
    {
        statusLabel = null; downloadBar = null;
        catalogDelay?.Stop();
        catalogDelay = null;
        catalogSearch = null;
        artGeneration++;
        body.Children.Clear();
        string key = $"{page}/{prefs.PinDriving}/{prefs.PinAchievements}";
        if (key != navKey) { navKey = key; nav.Children.Clear(); Navigation(); }
        notice.MaxWidth=210;
        notice.ToolTip=notice.Text;
        if (notice.Parent is Panel old) old.Children.Remove(notice); var tools = Row(); tools.Children.Add(notice);
        if (page is not ("设置" or "训练报告"))
        {
        Append(tools, Small("\uE72C", "重新扫描游戏和插件数据", () => _ = Refresh()));
        Append(tools, ActionBtn("添加游戏", AddGame, false, "\uE710"));
        }
        if (page=="驾驶中心" && RallyEnabled && SelectedNative==null)
            Append(tools,ActionBtn("训练报告",Report));
        var head = Pair(PageTitle(page switch { "成就攻略" or "驾驶中心" => "数据中心", "插件市场" => "插件中心", _ => page }), tools); body.Children.Add(head); body.Children.Add(Gap(18));
        if (warning != "") { body.Children.Add(Text(warning, 13, "#FFC974")); body.Children.Add(Gap(12)); }
        if (page is "驾驶中心" or "成就攻略" or "数据中心") DataTabs();
        if (page is "插件市场" or "插件中心") PluginTabs();
        switch (page) { case "成就攻略": Achievements(); break; case "首页": Home(); break; case "游戏库": Catalog(); break; case "训练报告": TrainingPage(); break; case "驾驶中心": DrivingPage(); break; case "数据中心": Dashboard(); break; case "插件市场": Market(); break; case "插件中心": Extensions(); break; case "游戏详情": GamePage(); break; case "HUD 管理": HudPage(); break; default: Settings(); break; }
    }
    void Section(string title, string more, Action go)
    {
        body.Children.Add(Gap(20)); body.Children.Add(Pair(Text(title, 19, fg, true), Button(Text(more + "   ›", 13, sub), go, bg, 4, 32))); body.Children.Add(Gap(12));
    }
    static BitmapImage? Decode(Game game, string type)
    {
        foreach (string file in Library.ArtworkCandidates(Library.Steam, game.Id, type == "library_hero"))
        try
        {
            var bmp = new BitmapImage(); bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = type == "library_hero" ? 1680 : 520;
            bmp.UriSource = new Uri(file); bmp.EndInit(); bmp.Freeze();
            return bmp;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FormatException or ArgumentException or System.Runtime.InteropServices.COMException) { }
        return null;
    }
    static LinearGradientBrush Fade(string a, string b, double angle = 0) => new(Brush(a).Color, Brush(b).Color, angle);
    Border Cover(Game g, bool hero)
    {
        string key = g.Id + (hero ? "library_hero" : "library_header");
        var cover = new Border { CornerRadius = new(glitch ? 6 : hero ? 16 : 10) };
        if (images.TryGetValue(key,out var pic)) cover.Background = Picture(pic!,hero);
        else
        {
            cover.Background = Fade("#29365C", "#1C5251", 22);
            if (!g.Local)
            {
                var task = FillCover(cover,g,hero,key,artGeneration);
                if (preview) pendingArt.Add(task);
            }
        }
        return cover;
    }

    static ImageBrush Picture(ImageSource image,bool hero) => new(image)
    {
        Stretch=Stretch.Uniform, AlignmentX=hero ? AlignmentX.Right : AlignmentX.Center
    };
    readonly SemaphoreSlim decoders = new(2);
    readonly List<Task> pendingArt = [];
    int artGeneration;
    async Task FillCover(Border target,Game game,bool hero,string key,int generation)
    {
        await decoders.WaitAsync();
        try
        {
            if (generation != artGeneration || closing) return;
            if (!images.TryGetValue(key,out var pic))
            {
                pic = await Task.Run(()=>Decode(game,hero ? "library_hero" : "library_header"));
                if (pic == null || closing) return;
                images.Add(key,pic);
            }
            if (generation != artGeneration) return;
            target.Background = Picture(pic!,hero);
            if (!hero) target.Child = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException or ArgumentException or NotSupportedException) { }
        finally { decoders.Release(); }
    }
    static string Played(Game g)
    {
        if (g.Running) return "正在运行";
        if (g.LastPlayed <= 0) return g.Local ? "本地添加" : "已安装";
        var date = DateTimeOffset.FromUnixTimeSeconds(g.LastPlayed).LocalDateTime;
        var day = (DateTime.Today - date.Date).Days;
        return (day == 0 ? "今天" : day == 1 ? "昨天" : date.ToString("MM 月 dd 日")) + " " + date.ToString("HH:mm");
    }
    void Home()
    {
        if (games.Count == 0) { body.Children.Add(Box(Text("尚未发现已安装的游戏，可通过右上角添加本地游戏。"), card, 14, 28)); Section("已连接工具", "插件中心", () => Go("插件中心")); Summary(); return; }
        Featured();
        var pinned = games.Where(x => prefs.Stars.Contains(x.Id)).ToList();
        Section(pinned.Count > 0 ? "我的收藏" : "最近玩过", "全部游戏  " + games.Count, () => { ClearCatalog(); Go("游戏库"); });
        var grid = new UniformGrid { Columns = 4, Rows = 1, Margin = new Thickness(-6, 0, -6, 0) };
        foreach (var item in (pinned.Count > 0 ? pinned : games.Where(x => x.Id != featuredId && x.LastPlayed > 0)).Take(4)) grid.Children.Add(Tile(item, false));
        if (grid.Children.Count == 0) body.Children.Add(Text("在游戏库中点亮星标，将常玩的游戏固定到这里。", 14, sub)); else body.Children.Add(grid);
        Section("工具概览", "管理插件", () => Go("插件中心")); Summary();
    }
    Button Star(Game g)
    {
        bool star = prefs.Stars.Contains(g.Id);
        return Small(star ? "\uE735" : "\uE734", star ? "取消收藏" : "加入收藏", () => { if (!prefs.Stars.Remove(g.Id)) prefs.Stars.Add(g.Id); Save(); Render(); }, star);
    }
    FrameworkElement Tile(Game g, bool full, long seconds = 0)
    {
        var tile = new StackPanel();
        var cover = Cover(g, false);
        cover.Height = 114;
        cover.SizeChanged += (_,e) =>
        {
            if (e.WidthChanged && e.NewSize.Width > 0)
                cover.Height = Math.Round(e.NewSize.Width * 215 / 460);
        };
        if (cover.Background is not ImageBrush) cover.Child = Text(g.Name, 15, fg, true, 12);
        tile.Children.Add(cover); tile.Children.Add(Gap(8));
        var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        caption.Children.Add(Text(g.Name, 14, fg, true)); caption.Children.Add(Gap(4)); var detail = full ? prefs.Catalog.Sort switch { GameSort.Size => g.Bytes > 0 ? $"{g.Bytes / 1073741824d:N1} GiB" : "大小未知", GameSort.Hours => TotalLabel(g, seconds), GameSort.Name => g.Local ? "本地添加" : "Steam", _ => Played(g) } : Played(g);
        caption.Children.Add(Text((g.Running && detail != "正在运行" ? "●  " : "") + detail, 12, g.Running ? lime : sub));
        var outer = new Grid { Margin = new Thickness(6, 0, 6, full ? 22 : 0) };
        if (full) caption.Margin = new Thickness(0, 0, 42, 0);
        tile.Children.Add(caption);
        var b = Button(tile, () => Details(g), bg, 0, double.NaN); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.ToolTip = g.Name; System.Windows.Automation.AutomationProperties.SetName(b,g.Name); outer.Children.Add(b);
        tile.Children.Insert(1,EdgeTrace(b));
        if (full) { var star = Star(g); star.HorizontalAlignment = HorizontalAlignment.Right; star.VerticalAlignment = VerticalAlignment.Bottom; outer.Children.Add(star); }
        return outer;
    }
    void Summary()
    {
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(-6, 0, -6, 0) };
        foreach (var p in plugins.Where(p => On(p) && p.Info.Scope != "session").Take(2))
        {
            var stack = new StackPanel(); stack.Children.Add(Text(p.Info.Name, 15, fg, true)); stack.Children.Add(Gap(8)); stack.Children.Add(Text(results.GetValueOrDefault(p.Info.Id)?.Summary ?? "读取中…", 13, sub));
            var b = Button(Pair(stack, Glyph("\uE76C", lime)), () => Go("插件中心"), card, 20, 89); b.Margin = new Thickness(6, 0, 6, 0); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; grid.Children.Add(b);
        }
        if (grid.Children.Count == 0) body.Children.Add(Text("暂未启用插件。", 14, sub)); else body.Children.Add(grid);
    }
}
