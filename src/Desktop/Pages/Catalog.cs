using System.Windows.Controls.Primitives;
namespace GamePilot;
partial class Shell
{
    void ClearCatalog(GameSource source = GameSource.All, bool favorites = false)
    {
        filter = ""; catalogPage = 0; catalogOffset = 0;
        prefs.Catalog.ClearFilters(source);
        prefs.Catalog.Favorites = favorites;
        Save();
    }

    void Catalog()
    {
        var q = prefs.Catalog;
        var totals = history.Rows.GroupBy(r => r.Id).ToDictionary(x => x.Key, x => x.Sum(r => r.Seconds));
        foreach (var game in games.Where(FromSteam)) totals[game.Id] = steamTotals[game.Id];
        var list = new UniformGrid { Columns = 4, Margin = new Thickness(-6, 20, -6, 0) };
        list.SizeChanged += (_, e) =>
        {
            int columns = CatalogColumns(e.NewSize.Width);
            if (list.Columns != columns) list.Columns = columns;
        };
        var bar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var count = Text("", 13, sub);
        var search = new TextBox { Text = filter, Width = 174, FontSize = 14, Foreground = Brush(fg), Background = Brush(hover), BorderThickness = new(0), CaretBrush = Brush(lime), VerticalContentAlignment = VerticalAlignment.Center, Height = 35, ToolTip = "输入游戏名称，多个关键词用空格分隔" };
        catalogSearch = search;
        System.Windows.Automation.AutomationProperties.SetName(search,"搜索游戏");
        var field = Row();
        field.Children.Add(Glyph("\uE721", sub, 15));
        var grid = new Grid();
        grid.Children.Add(search);
        var hint = Text("搜索游戏    Ctrl + F", 13, sub, false, 4); hint.IsHitTestVisible = false;
        grid.Children.Add(hint); Append(field, grid); bar.Children.Add(Box(field, hover, 8, 3));
        var empty = new StackPanel { Margin = new Thickness(0,48,0,12), HorizontalAlignment = HorizontalAlignment.Center };
        empty.Children.Add(Text("没有找到符合条件的游戏",17,fg,true));
        empty.Children.Add(Gap(8));
        empty.Children.Add(Text("换个关键词，或清除来源和收藏等条件。",13,sub));
        empty.Children.Add(Gap(16));
        empty.Children.Add(ActionBtn("查看全部游戏",() => { ClearCatalog(); Go("游戏库"); }));
        var pages = Row();
        void Fill()
        {
            artGeneration++;
            hint.Visibility = filter == "" ? Visibility.Visible : Visibility.Collapsed;
            list.Children.Clear();
            var matches = q.Apply(games, prefs.Stars, totals, filter).ToList();
            empty.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            int last = Math.Max(0,(matches.Count - 1) / CatalogSize);
            catalogPage = Math.Clamp(catalogPage,0,last);
            pages.Children.Clear();
            void Jump(int delta) { catalogPage += delta; Fill(); screen.ScrollToTop(); }
            if (last > 0)
            {
                if (catalogPage > 0) Append(pages,ActionBtn("上一页",() => Jump(-1)));
                Append(pages,Text($"{catalogPage+1} / {last+1}",13,sub));
                if (catalogPage < last) Append(pages,ActionBtn("下一页",() => Jump(1)));
            }
            foreach (var g in matches.Skip(catalogPage * CatalogSize).Take(CatalogSize))
                list.Children.Add(Tile(g, true, totals.GetValueOrDefault(g.Id)));
            count.Text = matches.Count == games.Count ? $"共 {games.Count} 款" : $"匹配 {matches.Count} / {games.Count} 款";
        }
        var delay = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        catalogDelay = delay;
        delay.Tick += (_, _) => { delay.Stop(); if (catalogSearch == search) Fill(); };
        search.TextChanged += (_, _) =>
        {
            delay.Stop();
            filter = search.Text;
            hint.Visibility = filter.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            catalogPage = 0;
            screen.ScrollToTop();
            if (filter.Length == 0) Fill(); else delay.Start();
        };
        void Update(Action edit) { edit(); catalogPage = 0; Save(); Go("游戏库"); }
        void Chip(Panel group, string label, bool selected, Action edit)
        {
            Append(group, Button(Text(label, 13, selected ? lime : fg, selected), () => Update(edit), selected ? "#31412A" : side, 11, 35), 6);
        }
        foreach (var (source, name) in new[] { (GameSource.All, "全部来源"), (GameSource.Steam, "Steam"), (GameSource.Local, "本地添加") })
            Chip(bar, name, q.Source == source, () => q.Source = source);
        Chip(bar, "收藏", q.Favorites, () => q.Favorites = !q.Favorites);
        Chip(bar, "运行中", q.Running, () => q.Running = !q.Running);
        body.Children.Add(Pair(bar, Button(Text("清空筛选", 13, sub), () => { ClearCatalog(); Go("游戏库"); }, bg, 5)));
        body.Children.Add(Gap(12));
        var sort = new WrapPanel(); sort.Children.Add(Text("排序", 13, sub, true, 3));
        foreach (var (key, name) in new[] { (GameSort.Recent, "最近游玩"), (GameSort.Hours, "累计时长"), (GameSort.Name, "名称"), (GameSort.Size, "占用空间") })
            Chip(sort, name + (q.Sort == key ? (q.Ascending ? "  ↑" : "  ↓") : ""), q.Sort == key, () => { q.Reverse = q.Sort == key && !q.Reverse; q.Sort = key; });
        sort.ToolTip = "再次选择当前排序项可切换顺序";
        var status = Row();
        status.Children.Add(count);
        status.Children.Add(pages);
        body.Children.Add(Pair(sort, status));
        body.Children.Add(empty);
        body.Children.Add(list);
        Fill();
    }
}
