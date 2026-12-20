namespace GamePilot;
partial class Shell
{
    string HudText(Game? g, bool demo)
    {
        var values = new Dictionary<string, string>();
        if (demo)
        {
            if (plugins.Any(p => p.Info.Id == "Session" && On(p))) { values["时长"] = "00:27:48"; values["时间"] = "21:36"; }
            if (g != null && GamePilot.Core.Adapters.DrivingSource.For(g) is { } source)
                AddTelemetry(values, new(20, .55, 0, -.25, source == GamePilot.Core.Adapters.DrivingSource.Wrc ? 1200 : null));
            values["今日"] = "42 分"; values["累计"] = "16 小时"; values["游戏"] = "GamePilot";
            if (plugins.Any(p => p.Info.Id == "Calendar" && On(p))) values["日期"] = "12/20 周日";
            if (plugins.Any(p => p.Info.Id == "Break" && On(p))) values["休息"] = "17:12 后";
        }
        else if (g != null)
        {
            if (NativeSnapshot(g)?.Frame?.Sample is { } sample) AddTelemetry(values, sample);
            values["游戏"] = g.Name.Length > 22 ? g.Name[..21] + "…" : g.Name;
            var rows = history.Rows.Where(x => x.Id == g.Id).ToList();
            values["今日"] = PlayHistory.Duration(rows.Where(x => x.Day == Today).Sum(x => x.Seconds)); values["累计"] = TotalLabel(g, rows.Sum(x => x.Seconds));
            foreach (var p in plugins.Where(p => p.Info.Scope == "session"))
            {
                var data = sessions.Data(g.Id, p.Info.Id); if (data == null) continue;
                foreach (var m in data.Metrics)
                {
                    if (p.Info.Id == "Session" || catalog.Contains(p)) values[m.Label] = m.Value;
                    else values["其他插件"] = (values.GetValueOrDefault("其他插件") + "  " + m.Label + " " + m.Value).Trim();
                }
            }
        }
        return Widgets.Compose(prefs.Hud, values);
    }
    void WidgetControls(OverlayOptions o)
    {

        Line("每行组件数", "按下面的顺序自动换行，缺少数据的组件会跳过。", Choice(["1", "2", "3", "4"], o.Columns - 1, i => o.Columns = i + 1));
        var order = Widgets.Order(o);
        foreach (var name in order)
        {
            var id = name switch { "日期" => "Calendar", "休息" => "Break", "时长" or "时间" => "Session", _ => "" };
            var available = id == "" || plugins.Any(p => p.Info.Id == id && On(p));
            bool show = Widgets.Visible(o, name);
            var buttons = Row();
            if (order.First() != name) Append(buttons, Small("\uE70E", "上移", () => Change(() => Widgets.Shift(o, name, -1))));
            if (order.Last() != name) Append(buttons, Small("\uE70D", "下移", () => Change(() => Widgets.Shift(o, name, 1))));
            Append(buttons, ActionBtn(show ? "移除" : "添加", () => Change(() => Widgets.Toggle(o, name)), !show));
            var label = Row(); label.Children.Add(Text(show ? "●" : "○", 12, show ? lime : sub)); label.Children.Add(Text(name, 14, fg, true, 12));
            label.Children.Add(Text(!available ? "安装并启用插件后可见" : name == "其他插件" ? "跟随第三方会话插件" : show ? "已添加" : "未添加", 12, sub, false, 18));
            body.Children.Add(Box(Pair(label, buttons), card, 10, 10)); body.Children.Add(Gap(6));
        }
        body.Children.Add(Gap(12));
    }
}
