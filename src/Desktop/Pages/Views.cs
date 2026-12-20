using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Controls.Primitives;
namespace GamePilot;
partial class Shell
{
    static SolidColorBrush Brush(string code) => new((Color)ColorConverter.ConvertFromString(code));
    static TextBlock Text(string s, double size = 14, string color = fg, bool bold = false, double indent = 0) => new()
    {
        Text = s,
        FontSize = size,
        Foreground = Brush(color),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(indent, 0, 0, 0),
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    static StackPanel Row() => new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    static Border Gap(double h) => new() { Height = h };
    static Border Box(UIElement child, string color = card, double radius = 12, double pad = 0) => new() { Background = Brush(color), CornerRadius = new(radius), Padding = new(pad), Child = child };
    static void DockTop(DockPanel p, UIElement child) { DockPanel.SetDock(child, Dock.Top); p.Children.Add(child); }
    static void Bottom(DockPanel p, UIElement child) { DockPanel.SetDock(child, Dock.Bottom); p.Children.Add(child); }
    static DockPanel Pair(UIElement left, UIElement right) { var d = new DockPanel(); DockPanel.SetDock(right, Dock.Right); d.Children.Add(right); d.Children.Add(left); return d; }
    static TextBlock Glyph(string code, string c = fg, double size = 16) { var t = Text(code, size, c); t.FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"); return t; }
    static readonly ControlTemplate TileStyle = (ControlTemplate)XamlReader.Parse("""
 <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
 <Border Name="tile" CornerRadius="8" Background="{TemplateBinding Background}" Padding="{TemplateBinding Padding}">
 <ContentPresenter VerticalAlignment="Center" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}"/></Border>
 <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="tile" Property="Opacity" Value="0.78"/></Trigger>
 <Trigger Property="IsPressed" Value="True"><Setter TargetName="tile" Property="Opacity" Value="0.55"/></Trigger>
 <Trigger Property="IsEnabled" Value="False"><Setter TargetName="tile" Property="Opacity" Value="0.55"/></Trigger></ControlTemplate.Triggers></ControlTemplate>
 """);
    static Button Button(UIElement content, Action click, string color = hover, double pad = 15, double height = 38)
    {
        var b = new Button { Content = content, Template = TileStyle, Background = Brush(color), Padding = new Thickness(pad, 0, pad, 0), Cursor = Cursors.Hand, Height = height, HorizontalContentAlignment = HorizontalAlignment.Center };
        b.Click += (_, _) => click(); return b;
    }
    static Button ActionBtn(string label, Action click, bool accent = false, string? icon = null)
    {
        var r = Row(); var c = accent ? bg : fg;
        if (icon != null) r.Children.Add(Glyph(icon, c, 14)); r.Children.Add(Text(label, 13, c, true, icon == null ? 0 : 8));
        return Button(r, click, accent ? lime : hover);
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
        body.Children.Clear(); nav.Children.Clear();
        foreach (var (name, icon) in new[] { ("首页", "\uE80F"), ("游戏库", "\uE7FC"), ("驾驶中心", "\uE7AD"), ("数据中心", "\uE9D9"), ("插件市场", "\uE719"), ("插件中心", "\uE74C"), ("HUD 管理", "\uE7F4"), ("设置", "\uE713") })
        {
            var active = page == name || page == "游戏详情" && name == "游戏库"; var r = Row(); var col = active ? lime : "#B1B8C4";
            r.Children.Add(Glyph(icon, col, 18)); r.Children.Add(Text(name, 15, col, active, 15));
            var b = Button(r, () => Go(name), active ? "#293229" : side, 16, 47);
            b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 0, 0, 6); nav.Children.Add(b);
        }
        if (notice.Parent is Panel old) old.Children.Remove(notice); var tools = Row(); tools.Children.Add(notice);
        Append(tools, Small("\uE72C", "重新扫描游戏和插件数据", () => _ = Refresh()));
        Append(tools, ActionBtn("添加游戏", AddGame, false, "\uE710"));
        var head = Pair(Text(page, 26, fg, true), tools); body.Children.Add(head); body.Children.Add(Gap(24));
        if (warning != "") { body.Children.Add(Text(warning, 13, "#FFC974")); body.Children.Add(Gap(12)); }
        switch (page) { case "首页": Home(); break; case "游戏库": Catalog(); break; case "驾驶中心": DrivingPage(); break; case "数据中心": Dashboard(); break; case "插件市场": Market(); break; case "插件中心": Extensions(); break; case "游戏详情": GamePage(); break; case "HUD 管理": HudPage(); break; default: Settings(); break; }
    }
    void Section(string title, string more, Action go)
    {
        body.Children.Add(Gap(20)); body.Children.Add(Pair(Text(title, 19, fg, true), Button(Text(more + "   ›", 13, sub), go, bg, 4, 32))); body.Children.Add(Gap(12));
    }
    BitmapImage? Art(Game game, string type)
    {
        var key = game.Id + type;
        if (images.TryGetValue(key, out var cache)) return cache;
        try
        {
            string? file = Library.Artwork(game.Id, type);
            if (file == null) return null;
            var bmp = new BitmapImage(); bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = type == "library_hero" ? 1680 : 520;
            bmp.UriSource = new Uri(file); bmp.EndInit(); bmp.Freeze();
            if (images.Count > 160) images.Clear(); images[key] = bmp; return bmp;
        }
        catch { return null; }
    }
    static LinearGradientBrush Fade(string a, string b, double angle = 0) => new(Brush(a).Color, Brush(b).Color, angle);
    Border Cover(Game g, bool hero)
    {
        var pic = Art(g, hero ? "library_hero" : "library_header") ?? Art(g, "library_600x900");
        return new Border { CornerRadius = new(hero ? 16 : 10), Background = pic == null ? Fade("#373B60", "#1D534C", 22) : new ImageBrush(pic) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Center } };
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
        var g = games[0];
        var hero = new Grid { Height = 285 };
        hero.Children.Add(Cover(g, true));
        var fade = Fade("#FC101419", "#10101419"); fade.GradientStops.Insert(1, new(Brush("#CC101419").Color, .34));
        hero.Children.Add(new Border { CornerRadius = new(16), Background = fade });
        var info = new StackPanel { Margin = new Thickness(34, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center };
        var tag = Row(); tag.Children.Add(Glyph("\uE823", lime, 15)); tag.Children.Add(Text(g.Running ? "正在运行" : g.LastPlayed > 0 ? "最近游玩" : "已安装", 13, lime, true, 9)); info.Children.Add(tag);
        info.Children.Add(Gap(14)); info.Children.Add(Text(g.Name, g.Name.Length > 30 ? 29 : 40, fg, true));
        info.Children.Add(Gap(7)); info.Children.Add(Text((g.Local ? "本地游戏" : "Steam") + "     /     " + Played(g) + (g.Bytes > 0 ? $"     /     {g.Bytes / 1073741824d:N1} GiB" : ""), 14, "#CCD3DA"));
        info.Children.Add(Gap(31)); var buttons = Row();
        buttons.Children.Add(ActionBtn(g.Running ? "查看详情" : "启动游戏", () => { if (g.Running) Details(g); else Launch(g); }, true, g.Running ? "\uE946" : "\uE768"));
        Append(buttons, ActionBtn(g.Id == "690790" && CanReport() ? "训练报告" : "游戏目录", () => { if (g.Id == "690790" && CanReport()) Report(); else OpenFolder(g); }));
        if (!g.Running) Append(buttons, ActionBtn("游戏详情", () => Details(g))); Append(buttons, Star(g)); info.Children.Add(buttons); hero.Children.Add(info); body.Children.Add(hero);
        var pinned = games.Where(x => prefs.Stars.Contains(x.Id)).ToList();
        Section(pinned.Count > 0 ? "我的收藏" : "最近玩过", "全部游戏  " + games.Count, () => { ClearCatalog(); Go("游戏库"); });
        var grid = new UniformGrid { Columns = 4, Rows = 1, Margin = new Thickness(-6, 0, -6, 0) };
        foreach (var item in (pinned.Count > 0 ? pinned : games.Skip(1).Where(x => x.LastPlayed > 0)).Take(4)) grid.Children.Add(Tile(item, false));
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
        var cover = Cover(g, false); cover.Height = full ? 123 : 114;
        if (Art(g, "library_header") == null && Art(g, "library_600x900") == null) cover.Child = Text(g.Name, 15, fg, true, 12);
        tile.Children.Add(cover); tile.Children.Add(Gap(10));
        var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        caption.Children.Add(Text(g.Name, 14, fg, true)); caption.Children.Add(Gap(4)); var detail = full ? prefs.Catalog.Sort switch { GameSort.Size => g.Bytes > 0 ? $"{g.Bytes / 1073741824d:N1} GiB" : "大小未知", GameSort.Hours => TotalLabel(g, seconds), GameSort.Name => g.Local ? "本地添加" : "Steam", _ => Played(g) } : Played(g);
        caption.Children.Add(Text((g.Running && detail != "正在运行" ? "●  " : "") + detail, 12, g.Running ? lime : sub));
        var outer = new Grid { Margin = new Thickness(6, 0, 6, full ? 22 : 0) };
        if (full) caption.Margin = new Thickness(0, 0, 42, 0);
        tile.Children.Add(caption);
        var b = Button(tile, () => Details(g), bg, 0, double.NaN); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.ToolTip = g.Name; outer.Children.Add(b);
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
