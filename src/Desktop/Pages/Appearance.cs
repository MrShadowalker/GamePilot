using System.Windows.Media.Animation;
namespace GamePilot;

partial class Shell
{
    // One desktop shell. The overlay keeps its own user-selected palette.
    static bool glitch;
    // Resolve locally. Every role includes a Chinese fallback on stock Windows.
    static readonly HashSet<string> Faces = Fonts.SystemFontFamilies.Select(f=>f.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
    static FontFamily Installed(string family, string fallback) => new(Faces.Contains(family) ? family : fallback);
    static readonly FontFamily ChineseFace = Installed("Noto Sans SC","Microsoft YaHei UI");
    static readonly FontFamily ReadingFace = Installed("Segoe UI Variable Text","Segoe UI");
    static FontFamily Face(string text,FontFamily latin) =>
        text.Any(c=>c >= 0x2e80 && c <= 0x9fff || c >= 0xff00) ? ChineseFace : latin;
    static readonly FontFamily DisplayFace = Installed("Segoe UI Variable Display","Segoe UI");
    static readonly FontFamily PosterFace = Installed("Impact","Arial Narrow");
    static readonly FontFamily FigureFace = Installed("Bahnschrift","Segoe UI");
    static readonly FontFamily CodeFace = Installed("Cascadia Mono","Consolas");
    static readonly Dictionary<string,SolidColorBrush> paints = new();
    static SolidColorBrush Brush(string key)
    {
        var code = key switch
        {
            bg => glitch ? "#0F0E15" : "#080F1D",
            side => glitch ? "#16151E" : "#0C1628",
            card => glitch ? "#201F2A" : "#111F35",
            hover => glitch ? "#34303C" : "#203653",
            lime => glitch ? "#FF7772" : "#56EBDD",
            sub or "#B1B8C4" => glitch ? "#BEB9C5" : "#A1B6D2",
            fg => glitch ? "#F3EDE2" : "#F0F7FF",
            "#31412A" or "#293229" or "#304026" => glitch ? "#411E29" : "#12353F",
            dim => glitch ? "#423841" : "#213650",
            _ => key
        };
        if (paints.TryGetValue(code,out var cached)) return cached;
        var paint = new SolidColorBrush((Color)ColorConverter.ConvertFromString(code));
        paint.Freeze();
        if (paints.Count < 160) paints.Add(code,paint);
        return paint;
    }

    static TextBlock Mono(string label, string color = sub, double size = 12)
    {
        var t = Text(label,size,color,true);
        t.FontFamily = Face(label,CodeFace);
        return t;
    }

    readonly DockPanel rail = new() { Margin = new Thickness(15,25,15,21) };
    readonly Border sidebar = new() { Width = 203 };
    FlightMark identity = null!;
    string? navKey;
    bool Motion => !preview && IsVisible && SystemParameters.ClientAreaAnimation && !prefs.ReduceMotion;
    void SetAppearance(bool useGlitch, bool save)
    {
        glitch = prefs.Glitch = useGlitch;
        if (save) Save();
        navKey = null;
        ((DockPanel)Content).Background = Brush(bg);
        Background = Brush(bg); Foreground = Brush(fg);
        sidebar.Background = Brush(side);
        sidebar.BorderBrush = Brush(dim);
        sidebar.BorderThickness = new Thickness(0,0,1,0);
        foot.Foreground = Brush(sub); notice.Foreground = Brush(lime);
        rail.Children.Clear();
        identity = new FlightMark(glitch);
        var brand = Button(identity,()=> { Go("首页"); if (Motion) identity.Play(); },side,0,47);
        brand.MouseEnter += (_,_)=> { if (Motion) identity.Play(); };
        brand.GotKeyboardFocus += (_,_)=> { if (Motion) identity.Play(); };
        System.Windows.Automation.AutomationProperties.SetName(brand,"GamePilot · 返回首页");
        brand.ToolTip = "返回首页";
        brand.Margin = new Thickness(0,0,0,29);
        DockTop(rail,brand);
        var bottom = new StackPanel();
        bottom.Children.Add(new Border { Background=Brush(dim),Height=1 });
        bottom.Children.Add(Gap(16));
        bottom.Children.Add(Text("●   本地模式",12,lime,true));
        bottom.Children.Add(Gap(7));
        if (foot.Parent is Panel old) old.Children.Remove(foot);
        bottom.Children.Add(foot);
        Bottom(rail,bottom);
        if (nav.Parent is ScrollViewer previous) previous.Content=null;
        rail.Children.Add(new ScrollViewer {Content=nav, VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
    }

    FrameworkElement ThemeButtons()
    {
        var choices = new System.Windows.Controls.Primitives.UniformGrid { Columns=2 };
        foreach (bool art in new[]{false,true})
        {
            string label = art ? "故障" : "极光";
            var sample = new FlightMark(art) { Width=246,Height=75 };
            var b = Button(ThemePreview(art,sample),() => {
                if (glitch == art) { if (Motion) sample.Play(); return; }
                double y=screen.VerticalOffset;
                SetAppearance(art,true);
                Render(); screen.ScrollToVerticalOffset(y); EnterPage();
            },card,0,double.NaN);
            b.MouseEnter += (_,_) => { if (Motion) sample.Play(); };
            b.GotKeyboardFocus += (_,_) => { if (Motion) sample.Play(); };
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Margin = new Thickness(art ? 6 : 0,0,art ? 0 : 6,0);
            System.Windows.Automation.AutomationProperties.SetName(b,label + (art==glitch ? " · 当前主题" : " · 切换主题"));
            b.ToolTip = (art ? "故障艺术" : "极光科技") + (art==glitch ? " · 当前主题" : " · 切换主题");
            choices.Children.Add(b);
        }
        return choices;
    }

    static FrameworkElement PageTitle(string title)
    {
        var line = Row();
        string label = title switch
        {
            "首页" => "LAUNCHPAD", "游戏详情" => "OVERVIEW", "游戏库" => "LIBRARY",
            "数据中心" => "INSIGHTS", "插件中心" => "PLUGINS", "HUD 管理" => "OVERLAY",
            "训练报告" => "TRAINING", "设置" => "SYSTEM", _ => ""
        };
        line.Children.Add(Text(title,25,fg,true));
        Append(line,Mono("//  "+label,lime,12),15);
        return line;
    }

    Border EdgeTrace(Button target,bool selected=false)
    {
        var line=new Border { Height=2,IsHitTestVisible=false,Opacity=selected ? 1 : 0,
            Background=Fade(glitch ? "#FF365D" : "#6789FF",glitch ? "#5CE8FF" : lime) };
        void Pulse()
        {
            if (!Motion) return;
            var scale=new ScaleTransform(1,1);
            line.RenderTransform=scale;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(310)) {
                FillBehavior=FillBehavior.Stop,EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut } });
            if (!selected) line.BeginAnimation(OpacityProperty,new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(520)) {
                BeginTime=TimeSpan.Zero,FillBehavior=FillBehavior.Stop });
        }
        target.MouseEnter += (_,_) => Pulse();
        target.GotKeyboardFocus += (_,_) => Pulse();
        if (selected) line.Loaded += (_,_)=> Pulse();
        return line;
    }

    void EnterPage()
    {
        body.BeginAnimation(OpacityProperty,null);
        body.RenderTransform = Transform.Identity;
        if (!Motion) return;
        if (glitch) { identity.Play(); return; }
        var shift = new TranslateTransform();
        body.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(7,0,TimeSpan.FromMilliseconds(145)) {
            EasingFunction=new QuadraticEase { EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop });
        body.BeginAnimation(OpacityProperty,new DoubleAnimation(.81,1,TimeSpan.FromMilliseconds(120)) { FillBehavior=FillBehavior.Stop });
    }
}
