using System.Windows.Controls.Primitives;
namespace GamePilot;
partial class Shell
{
    void ClearCatalog(GameSource source = GameSource.All)
    {
        filter = "";
        prefs.Catalog.ClearFilters(source);
        Save();
    }

    void Catalog()
    {
        var q = prefs.Catalog;
        var totals = history.Rows.GroupBy(r => r.Id).ToDictionary(x => x.Key, x => x.Sum(r => r.Seconds));
        foreach (var game in games.Where(FromSteam)) totals[game.Id] = steamTotals[game.Id];
        var list = new UniformGrid { Columns = 4, Margin = new Thickness(-6, 20, -6, 0) };
        var bar = Row();
        var count = Text("", 13, sub);
        var search = new TextBox { Text = filter, Width = 164, FontSize = 14, Foreground = Brush(fg), Background = Brush(hover), BorderThickness = new(0), CaretBrush = Brush(lime), VerticalContentAlignment = VerticalAlignment.Center, Height = 35, ToolTip = "输入游戏名称，多个关键词用空格分隔" };
        var field = Row();
        field.Children.Add(Glyph("\uE721", sub, 15));
        var grid = new Grid();
        grid.Children.Add(search);
        var hint = Text("搜索游戏", 13, sub, false, 4); hint.IsHitTestVisible = false;
        grid.Children.Add(hint); Append(field, grid); bar.Children.Add(Box(field, hover, 8, 3));
        void Fill()
        {
            hint.Visibility = filter == "" ? Visibility.Visible : Visibility.Collapsed;
            list.Children.Clear();
            foreach (var g in q.Apply(games, prefs.Stars, totals, filter))
                list.Children.Add(Tile(g, true, totals.GetValueOrDefault(g.Id)));
            count.Text = list.Children.Count == 0 ? "无匹配" : $"{list.Children.Count} / {games.Count} 款";
        }
        search.TextChanged += (_, _) => { filter = search.Text; Fill(); };
        void Update(Action edit) { edit(); Save(); Render(); }
        void Chip(Panel group, string label, bool selected, Action edit)
        {
            Append(group, Button(Text(label, 13, selected ? lime : fg, selected), () => Update(edit), selected ? "#31412A" : side, 11, 35), 6);
        }
        foreach (var (source, name) in new[] { (GameSource.All, "全部来源"), (GameSource.Steam, "Steam"), (GameSource.Local, "本地添加") })
            Chip(bar, name, q.Source == source, () => q.Source = source);
        Chip(bar, "收藏", q.Favorites, () => q.Favorites = !q.Favorites);
        Chip(bar, "运行中", q.Running, () => q.Running = !q.Running);
        body.Children.Add(Pair(bar, Button(Text("清空筛选", 13, sub), () => { ClearCatalog(); Render(); }, bg, 5)));
        body.Children.Add(Gap(12));
        var sort = Row(); sort.Children.Add(Text("排序", 13, sub, true, 3));
        foreach (var (key, name) in new[] { (GameSort.Recent, "最近游玩"), (GameSort.Hours, "累计时长"), (GameSort.Name, "名称"), (GameSort.Size, "占用空间") })
            Chip(sort, name + (q.Sort == key ? (q.Ascending ? "  ↑" : "  ↓") : ""), q.Sort == key, () => { q.Reverse = q.Sort == key && !q.Reverse; q.Sort = key; });
        Append(sort, Text("再点一次切换顺序", 12, sub), 12);
        body.Children.Add(Pair(sort, count)); body.Children.Add(list); Fill();
    }
}
