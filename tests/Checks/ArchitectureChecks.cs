using GamePilot.Core;
using GamePilot.Core.Adapters;
using GamePilot.Sdk;

static class ArchitectureChecks
{
    public static async Task Run(string output, Action<bool, string> check)
    {
        Plugin PluginOf(string name, string[] emits, string[] wants) => new(new Manifest(name, name, "", 2, "session", Provides: emits, Requires: wants), "");
        var producer = PluginOf("Source", ["test.speed"], [Topics.Clock]);
        var consumer = PluginOf("Consumer", ["test.report"], ["test.speed"]);
        CapabilityPlan Plan(params Plugin[] all) => CapabilityPlan.Resolve("one", all, new());
        check(Plan(producer, producer).Ordered.Count == 0, "duplicate plugin id");
        check(Plan(consumer, producer).Ordered.SequenceEqual([producer, consumer]), "provider before consumer");
        check(Plan(consumer).Blocked["Consumer"].Contains("test.speed"), "missing requirement");
        check(Plan(consumer, producer, PluginOf("Second", ["test.speed"], [])).Blocked.Count == 3, "conflicting sources and downstream blocked");
        check(Plan(consumer, PluginOf("Loop", ["test.speed"], ["test.report"])).Blocked.Values.All(x => x.Contains("环")) &&
            Plan(consumer, PluginOf("Loop", ["test.speed"], ["test.report"])).Ordered.Count == 0, "cycle excluded");
        check(!CapabilityPlan.Valid(PluginOf("Spoof", [Topics.Clock], []).Info), "reserved capabilities");
        check(!CapabilityPlan.Valid(PluginOf("Bad", ["a..b"], []).Info), "invalid capability");
        check(CapabilityPlan.Resolve("one", [producer, consumer], new Profile { Off = ["Source"] }).Blocked.ContainsKey("Consumer"), "per-game disable propagated");
        var bus = new SessionBus("one");
        var other = new SessionBus("two");
        var lease = bus.Attach("Source");
        bus.Publish(producer.Info, lease, [Signal.From("test.speed", new { v = 8 })]);
        var first = bus.Read(consumer.Info)!.Frames.Single();
        check(first == bus.Read(consumer.Info)!.Frames.Single() && first.GameId == "one" && other.Read(consumer.Info) == null, "fan-out and isolation");
        check(bus.Read(producer.Info)!.Frames.Single().Data.Topic == Topics.Clock, "only subscribed data");
        bus.Publish(producer.Info, lease, [Signal.From("test.speed", new { v = 15 })]);
        check(bus.Read(consumer.Info)!.Frames.Single().Sequence > first.Sequence, "newest snapshot wins");
        try { bus.Publish(producer.Info, lease, [Signal.From("test.invalid", new { n = 1 })]); throw new Exception("undeclared"); }
        catch (InvalidDataException) { check(true, "undeclared output rejected"); }
        bus.Detach("Source", lease);
        bus.Attach("Source");
        bus.Publish(producer.Info, lease, [Signal.From("test.speed", new { v = 7 })]);
        check(bus.Read(consumer.Info) == null, "late data after detach ignored");
        check(RallyCsv.Read(new StringReader("t,kmh,d\n0,0,-20.28")).Single().Sample.StagePositionM == -20.28, "signed stage position before start");
        var summary = RallyReplay.Analyze(new StringReader("t,kmh,brake\n0,36,\n1,72,0\n2,,0.7\n"));
        check(summary.Frames == 3 && summary.SpeedMps.Mean == 15 && summary.Brake.Count == 2 && summary.BrakeActive == 1, "units and missing observations");
        check(RallyReplay.Analyze(new StringReader("t,kmh\n0,72")).Brake.Mean == null, "unknown brake stays unknown");
        foreach (var rows in new[] { "1,20,1.2", "2,NaN,0", "1,20,0\n0,20,0", "0,3" })
        {
            try { RallyReplay.Analyze(new StringReader("t,kmh,brake\n" + rows)); throw new Exception("bad recording"); }
            catch (InvalidDataException) { check(true, "reject malformed recording"); }
        }
        var p = PluginFixtures.Discover(Path.Combine(output, "plugins")).Single(x => x.Info.Id == "Session");
        var b = PluginFixtures.Discover(Path.Combine(output, "catalog")).Single(x => x.Info.Id == "Break");
        var dependent = b with { Info = b.Info with { Requires = [Topics.Clock, "activity.elapsed"], Optional = [] } };
        var game = new Game("one", "demo", "", 0, 0, true);
        var prefs = new Preferences();
        using var sessions = new Sessions();
        sessions.Sync([game], [dependent, p], prefs);
        for (int i = 0; i < 60 && sessions.Data("one", "Break") == null; i++) await Task.Delay(50);
        check(sessions.Data("one", "Break")?.Api == 2 && sessions.Data("one", "Session")?.Api == 2, "two processes exchange frames");
        sessions.Sync([game], [dependent], prefs);
        check(sessions.Count == 0 && sessions.State("one", "Break").Contains("缺少"), "disconnect cascades to dependent");
        sessions.Sync([game], [b], prefs);
        for (int i = 0; i < 60 && sessions.Data("one", "Break") == null; i++) await Task.Delay(50);
        check(sessions.Data("one", "Break")?.Api == 2, "optional provider absent");
    }
}
