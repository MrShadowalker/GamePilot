namespace GamePilot;
partial class Shell
{
    string pluginSearch = "";
    int pluginStatus;
    string? domain;

    bool PluginMatches(Plugin p)
    {
        return (page!="插件中心"||pluginStatus==0||On(p)==(pluginStatus==1)) && PluginMatches(p.Info);
    }
    bool PluginMatches(Manifest m)
    {
        if (domain != null && m.Domains?.Contains(domain) != true) return false;
        var text = $"{m.Name} {m.Id} {m.Publisher} {m.Description} {Describe(m)} {string.Join(" ", m.Domains ?? [])} {string.Join(" ", m.Provides ?? [])}";
        return pluginSearch.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));
    }
    static string DomainName(string tag) => tag switch
    {
        "driving" => "驾驶", "rally" => "拉力赛", "activity" => "游玩", "wellbeing" => "休息", "library" => "游戏库", _ => tag
    };

    void PluginTabs()
    {
        var tabs = Row();
        foreach (var (name, label) in new[] { ("插件中心", "已安装"), ("插件市场", "插件市场") })
            Append(tabs, Button(Text(label, 14, page == name ? lime : fg, true), () => { pluginStatus = marketFilter = 0; ResetMarket(); Go(name); }, page == name ? "#31412A" : hover, 16, 36), 5);
        if(page=="插件市场" && (onlinePage || marketDetail!=null || marketPublisher!=null))
        {
            body.Children.Add(Pair(tabs,ActionBtn("返回上一级",()=>{onlinePage=false;Browse();})));
            body.Children.Add(Gap(16));
            return;
        }
        var search = new TextBox { Text = pluginSearch, Width = 180, Height = 34, FontSize = 14, Background = Brush(hover), Foreground = Brush(fg), CaretBrush = Brush(lime), BorderThickness = new(0), Padding = new(8), ToolTip = "按名称、分类、标签或能力搜索，按回车确认" };
        void Submit() { pluginSearch = search.Text.Trim(); Render(); }
        search.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Submit(); };
        var tools = Row(); tools.Children.Add(search);
        Append(tools, ActionBtn("搜索", Submit));
        Append(tools, ActionBtn("重置", () => { domain = null; pluginStatus = marketFilter = 0; pluginSearch = ""; Render(); }));
        body.Children.Add(Pair(tabs, tools)); body.Children.Add(Gap(12));
        var tags = new WrapPanel();
        void Tag(string? key)
        {
            var b = Button(Text(key == null ? "全部分类" : DomainName(key), 13, domain == key ? lime : sub), () => { domain = key; Render(); }, domain == key ? "#31412A" : hover, 12, 32);
            b.Margin = new Thickness(4, 0, 2, 4); tags.Children.Add(b);
        }
        Tag(null);
        foreach (var tag in plugins.Concat(catalog).Select(p=>p.Info).Concat(marketReleases.Where(_=>page=="插件市场").Select(r=>r.Info)).SelectMany(m=>m.Domains??[]).Distinct().Order()) Tag(tag);
        body.Children.Add(tags); body.Children.Add(Gap(10));
        if (page == "插件中心")
        {
            body.Children.Add(Choice(["全部状态", "已启用", "已停用"], pluginStatus, i => pluginStatus = i));
            body.Children.Add(Gap(12));
        }
    }
}
