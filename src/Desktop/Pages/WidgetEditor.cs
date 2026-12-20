namespace GamePilot;
partial class Shell
{
    string HudText(Game? g, bool demo)
    {
        var layout=HudPlan.Layout(prefs,g);
        var values = new Dictionary<string, string>();
        if (g!=null && layout.AchievementProgress && AchievementCount(g) is {} earned) values["成就"]=earned;
        if (demo)
        {
            if (plugins.Any(p => p.Info.Id == "Session" && On(p))) { values["时长"] = "00:27:48"; values["时间"] = "21:36"; }
            if (TelemetryFor(g))
                AddTelemetry(values,new(20,.55,0,-.25,HudPlan.Allows(g,"赛段距离",true) ? 1200 : null));
            values["近七日"]="8 小时"; values["今日场次"]="2 次";
            values["今日"] = "42 分"; values["累计"] = "16 小时"; values["游戏"] = g==null ? "GamePilot" : g.Name.Length>22 ? g.Name[..21]+"…" : g.Name;
            if (plugins.Any(p => p.Info.Id == "Calendar" && On(p))) values["日期"] = "12/20 周日";
            if (plugins.Any(p => p.Info.Id == "Break" && On(p))) values["休息"] = "17:12 后";
        }
        else if (g != null)
        {
            if (TelemetryFor(g))
            {
                if (Detect.Rally(g) && pulse.Received is long at && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-at is >=0 and <=3000 && pulse.Sample is {} rally)
                    AddTelemetry(values,rally);
                else if (NativeSnapshot(g)?.Frame?.Sample is { } sample) AddTelemetry(values,sample);
            }
            values["游戏"] = g.Name.Length > 22 ? g.Name[..21] + "…" : g.Name;
            var rows = history.Rows.Where(x => x.Id == g.Id).ToList();
            if (layout.TodaySessions) values["今日场次"]=rows.Where(x=>x.Day==Today).Select(x=>x.Session).Distinct().Count()+" 次";
            if (layout.Weekly) values["近七日"]=PlayHistory.Duration(rows.Where(x=>x.Day>=Today.AddDays(-6) && x.Day<=Today).Sum(x=>x.Seconds));
            values["今日"] = PlayHistory.Duration(rows.Where(x => x.Day == Today).Sum(x => x.Seconds)); values["累计"] = TotalLabel(g, rows.Sum(x => x.Seconds));
            foreach (var p in plugins.Where(p => p.Info.Scope == "session" && On(p) && !prefs.For(g.Id).Off.Contains(p.Info.Id) && (p.Info.GameIds==null || p.Info.GameIds.Contains(g.Id))))
            {
                var data = sessions.Data(g.Id, p.Info.Id); if (data == null) continue;
                foreach (var m in data.Metrics)
                {
                    if (p.Info.Id == "Session" || catalog.Contains(p)) values[m.Label] = m.Value;
                    else values["其他插件"] = (values.GetValueOrDefault("其他插件") + "  " + m.Label + " " + m.Value).Trim();
                }
            }
        }
        var allowed=demo ? HudModules(g,layout) : null;
        bool telemetry=TelemetryFor(g);
        foreach(var key in values.Keys.ToArray())
            if (!(allowed?.Contains(key) ?? HudPlan.Allows(g,key,telemetry))) values.Remove(key);
        return Widgets.Compose(layout,values);
    }
    void WidgetControls(OverlayOptions o,Game? game,Action<Action> commit)
    {

        Line("每行组件数", "按下面的顺序自动换行，缺少数据的组件会跳过。", HudChoices(["1", "2", "3", "4"], o.Columns - 1, i => commit(()=>o.Columns = i + 1)));
        var order = HudModules(game,o);
        foreach (var name in order)
        {
            bool show = Widgets.Visible(o, name);
            var buttons = Row();
            if (order.First() != name) Append(buttons, Small("\uE70E", "上移", () => commit(() => Widgets.Shift(o, name, -1,order))));
            if (order.Last() != name) Append(buttons, Small("\uE70D", "下移", () => commit(() => Widgets.Shift(o, name, 1,order))));
            Append(buttons, ActionBtn(show ? "移除" : "添加", () => commit(() => Widgets.Toggle(o, name)), !show));
            var label = Row(); label.Children.Add(Text(show ? "●" : "○", 12, show ? lime : sub)); label.Children.Add(Text(name, 14, fg, true, 12));
            label.Children.Add(Text(name is "今日场次" or "近七日" ? "本机游玩记录" : name == "其他插件" ? "跟随第三方会话插件" : show ? "已添加" : "未添加", 12, sub, false, 18));
            body.Children.Add(Box(Pair(label, buttons), card, 10, 10)); body.Children.Add(Gap(6));
        }
        body.Children.Add(Gap(12));
    }
}
