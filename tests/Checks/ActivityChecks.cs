using GamePilot.Core;
using GamePilot.Sdk;
static class ActivityChecks
{
    public static async Task Run(string dir, string output, Action<bool, string> check)
    {
        HudChecks.Run(dir,check);
        var time = new DateTimeOffset(new DateTime(2026, 1, 2, 23, 59, 56, DateTimeKind.Local));
        var a = new Game("a", "Test A", "", 0, 0, true);
        var b = a with { Id = "b", Name = "Test B" };
        var path = Path.Combine(dir, "playtime.json");
        var db = PlayHistory.Open(path);
        db.Update([a], time);
        db.Update([a, b], time.AddSeconds(8));
        check(db.Rows.Count == 2 && db.Rows.All(x => x.Seconds == 4) && db.Rows[0].Session == db.Rows[1].Session, "one session spans midnight");
        db.Update([b], time.AddSeconds(10)); db.Update([], time.AddSeconds(15));
        var restored = PlayHistory.Open(path);
        check(restored.Rows.Where(x => x.Id == "a").Sum(x => x.Seconds) == 10 && restored.Rows.Single(x => x.Id == "b").Seconds == 7, "independent concurrent history persists");
        restored.Update([a], time.AddSeconds(16)); restored.Update([a], time.AddMinutes(35)); restored.Update([], time.AddMinutes(35).AddSeconds(2));
        check(restored.Rows.Sum(x => x.Seconds) == 19, "sleep gap excluded");
        var o = new OverlayOptions();
        Widgets.Toggle(o, "今日"); Widgets.Shift(o, "时间", -1); o.Columns = 2;
        var values = new Dictionary<string, string> { { "时间", "12:00" }, { "时长", "01:02" }, { "今日", "60" }, { "累计", "70" } };
        check(Widgets.Compose(o, values) == "时间  12:00   ·   时长  01:02\n今日  60", "ordered widgets and line wrap");
        Widgets.Toggle(o, "时长"); Widgets.Toggle(o, "时间"); Widgets.Toggle(o, "今日");
        check(Widgets.Compose(o, values) == "", "hidden widgets leave no HUD");
        var plugins = PluginFixtures.Discover(Path.Combine(output, "catalog"));
        check(plugins.Count == 2 && plugins.All(p => p.Info.Scope == "session"), "offline catalog available");
        var prefs = new Preferences { Hud = o }; prefs.Installed.Add("Calendar");
        var settings = Path.Combine(dir, "new-settings.json"); prefs.Save(settings);
        var loaded = Preferences.Load(settings);
        check(loaded.Installed.SetEquals(["Calendar"]) && Widgets.Order(loaded.Hud).First() == "时间", "registration and HUD layout survive restart");
        using var live = new Sessions();
        live.Sync([a], plugins, prefs);
        for (int i = 0; i < 60 && plugins.Any(p => live.Data("a", p.Info.Id) == null); i++) await Task.Delay(50);
        check(live.Data("a", "Calendar")?.Metrics.First().Label == "日期" && live.Data("a", "Break")?.Metrics.First().Label == "休息", "both optional plugins stream metrics");
        live.Sync([a], plugins.Where(p => p.Info.Id == "Break"), prefs);
        check(live.Count == 1 && live.Data("a", "Calendar") == null, "unregister one plugin without stopping another");
    }
}
