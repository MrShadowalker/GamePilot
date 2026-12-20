namespace GamePilot;
partial class Shell
{
    void Navigation()
    {
        void Link(string name, string icon, bool parent = false)
        {
            var active = page == name || parent;
            var row = Row();
            var color = active ? lime : "#B1B8C4";
            row.Children.Add(Glyph(icon, color, 18));
            row.Children.Add(Text(name, 15, color, active, 15));
            var button = Button(row, () => Navigate(name), active ? "#293229" : side, 16, 44);
            if (active && !glitch) button.Background = Fade("#15414F","#11243D");
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            var slot = new StackPanel { Margin = new Thickness(0,0,0,3) };
            slot.Children.Add(button);
            slot.Children.Add(EdgeTrace(button,active));
            nav.Children.Add(slot);
        }
        Link("首页", "\uE80F");
        Link("游戏库", "\uE7FC", page == "游戏详情");
        Link("数据中心", "\uE9D9", page == "训练报告" || page == "驾驶中心" && !prefs.PinDriving || page == "成就攻略" && !prefs.PinAchievements);
        Link("插件中心", "\uE74C", page == "插件市场");
        Link("HUD 管理", "\uE7F4");
        Link("设置", "\uE713");
        if (!prefs.PinDriving && !prefs.PinAchievements) return;
        nav.Children.Add(Gap(15));
        nav.Children.Add(Text("快捷入口", 12, sub, false, 15));
        nav.Children.Add(Gap(7));
        if (prefs.PinDriving) Link("驾驶中心", "\uE7AD");
        if (prefs.PinAchievements) Link("成就攻略", "\uE735");
    }

    void Navigate(string name)
    {
        if (name == "设置" && page != "设置" && release != null) { OpenSettings(SettingsArea.Updates); return; }
        if (name == "HUD 管理") { OpenHud(null); return; }
        if (name == "驾驶中心") { driveGame = driverFilter = runKey = null; }
        if (name == "成就攻略") { OpenAchievements(null); return; }
        Go(name);
    }

    void DataTabs()
    {
        var tabs = Row();
        foreach (var (name, label) in new[] { ("数据中心", "游玩时长"), ("成就攻略", "成就与攻略"), ("驾驶中心", "驾驶中心") })
            Append(tabs, Button(Text(label, 14, page == name ? lime : fg, page == name), () => Navigate(name), page == name ? "#31412A" : hover, 16, 36), 5);
        bool driving = page == "驾驶中心";
        var pin = driving ? prefs.PinDriving : prefs.PinAchievements;
        body.Children.Add(page == "数据中心" ? tabs : Pair(tabs, ActionBtn(pin ? "取消固定" : "固定到侧栏", () =>
        {
            if (driving) prefs.PinDriving = !pin; else prefs.PinAchievements = !pin;
            Save(); Render();
        }, false, "\uE718")));
        body.Children.Add(Gap(18));
    }
}
