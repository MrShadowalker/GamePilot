namespace GamePilot;
partial class Shell
{
    readonly List<Plugin> catalog = Plugins.Discover(Path.Combine(home, "catalog")).Where(p => p.Info.Id is "Calendar" or "Break" && p.Info.Scope == "session").ToList();
    int marketFilter;
    void Register(Plugin p)
    {
        if (busy) { notice.Text = "正在刷新，请稍后重试"; return; }
        if (plugins.Contains(p)) { plugins.Remove(p); prefs.Installed.Remove(p.Info.Id); }
        else if (!plugins.Any(x => x.Info.Id == p.Info.Id)) { plugins.Add(p); prefs.Installed.Add(p.Info.Id); prefs.Disabled.Remove(p.Info.Id); }
        Save(); SyncLive(); Render();
    }
    void Market()
    {
        body.Children.Add(Pair(Text("本地目录    /    随版本提供，可离线安装", 14, sub), Choice(["全部", "可安装", "已安装"], marketFilter, i => marketFilter = i)));
        body.Children.Add(Gap(22));
        var items = catalog.Concat(plugins.Where(p => !catalog.Contains(p))).Where(PluginMatches).Where(p => marketFilter == 0 || plugins.Contains(p) == (marketFilter == 2)).ToList();
        foreach (var p in items)
        {
            var installed = plugins.Contains(p); var optional = catalog.Contains(p);
            var conflict = !installed && plugins.Any(x => x.Info.Id == p.Info.Id);
            var stack = new StackPanel(); var row = Row(); row.Children.Add(Glyph(p.Info.Scope == "session" ? "\uE916" : "\uE9D9", lime, 19));
            row.Children.Add(Text(p.Info.Name, 17, fg, true, 12));
            row.Children.Add(Text(!installed ? "可选组件" : On(p) ? "已启用" : "已停用", 13, installed && On(p) ? lime : sub, false, 16)); stack.Children.Add(row);
            stack.Children.Add(Gap(8)); stack.Children.Add(Text(p.Info.Description, 13, sub));
            stack.Children.Add(Gap(8)); stack.Children.Add(Text(Describe(p.Info) + "    /    " + p.Info.Id, 12, sub));
            var tools = Row();
            if (installed) Append(tools, ActionBtn("管理", () => { pluginSearch = p.Info.Name; pluginStatus = 0; Go("插件中心"); }));
            if (optional && !conflict) Append(tools, ActionBtn(installed ? "卸载" : "安装", () => Register(p), !installed));
            if (conflict) tools.Children.Add(Text("存在同名插件", 12, sub));
            body.Children.Add(Box(Pair(stack, tools), card, 15, 19)); body.Children.Add(Gap(12));
        }
        if (items.Count == 0) body.Children.Add(Text("该分类暂无插件。", 14, sub));
        body.Children.Add(Text("卸载会停止并取消注册可选插件。离线安装包保留，可随时重新安装。", 13, sub));
    }
}
