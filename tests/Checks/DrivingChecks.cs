using GamePilot.Core.Adapters;
using GamePilot.Core.Activity;
using GamePilot.Core;
using GamePilot.Core.Domains.Driving;
using GamePilot.Sdk;
using System.Text.Json;

static class DrivingChecks
{
    public static async Task Run(string dir, string output, Action<bool, string> check)
    {
        WrcChecks.Run(dir, check);
        await LiveChecks.Run(dir, check);
        var clock = PluginFixtures.Discover(Path.Combine(output, "plugins")).Single(p => p.Info.Id == "Session");
        var observer = clock with { Info = clock.Info with { Requires = [Topics.Clock, Topics.Driving] } };
        Game car = new(RallyBridge.GameId, "Test", "", 0, 0, true);
        using (var sessions = new Sessions())
        {
            var options = new Preferences();
            sessions.Sync([car], [observer], options); check(sessions.Count == 0, "unavailable feed blocks observer");
            sessions.Sync([car], [observer], options, RallyBridge.Feed);
            var lease = sessions.Subscription(car.Id) ?? throw new Exception("no subscription");
            sessions.Deliver(car.Id, lease, Signal.From(Topics.Driving, new DrivingSample(20, .2, .1, -.1, 80)));
            for (int i = 0; i < 60 && sessions.Data(car.Id, "Session") == null; i++) await Task.Delay(50);
            check(sessions.Data(car.Id, "Session") != null, "host feed reaches v2 process");
            sessions.Deliver(car.Id, lease);
            for (int i = 0; i < 60 && sessions.Data(car.Id, "Session") != null; i++) await Task.Delay(50);
            check(sessions.Data(car.Id, "Session") == null && sessions.State(car.Id, "Session") == "等待数据", "expired frame cleared");
            sessions.Sync([car], [observer], options); check(sessions.Subscription(car.Id) == null && sessions.Count == 0, "feed disabled detaches observer");
            sessions.Sync([car with { Id = "other" }], [observer], options, RallyBridge.Feed); check(sessions.Count == 0, "no cross-game telemetry");
        }
        var vdf = """
        "UserLocalConfigStore" { "Software" { "valve" { "Steam" { "apps" {
          "1" { "cloud" { "Playtime" "20" } "Playtime" "1234" "Playtime2wks" "74" }
          "2" { "Playtime" "0" } "3" {"Playtime" "-1"}
        } } } } }
        """;
        var times = SteamHours.Parse(new StringReader(vdf));
        check(times.Count == 2 && times["1"] == 1234 * 60 && times["2"] == 0, "Steam app total only, distinct unknown and zero");
        try { SteamHours.Parse(new StringReader(vdf[..^2])); throw new Exception("invalid cache accepted"); }
        catch (InvalidDataException) { check(true, "partial Steam cache rejected"); }

        DrivingSample A = new(10, 0, 0.4, -.4, -3);
        DrivingSample B = new(20, 1, 0, .1, 1);
        var metrics = DrivingEngine.Analyze([(0, A), (100, A), (200, B), (600, B), (1800, A), (2000, A)]);
        check(metrics.Frames == 6 && metrics.Gaps == 1 && metrics.CoveredMs == 800 && metrics.BrakeEvents == 2, "sustained brake episodes, gaps reset state");
        check(metrics.BrakeShare == .5 && metrics.ThrottleShare == .5 && metrics.TopKmh == 72 && metrics.AverageKmh == 54, "duration weighted metrics");
        check(metrics.SteeringRate == .625, "absolute steering rate");
        var lost = DrivingEngine.Analyze([(0, A with { Brake = null }), (100, B)]);
        check(lost.BrakeShare == null && lost.BrakeEvents == null && lost.OverlapShare == null, "no fabricated release");
        var stopped = DrivingEngine.Analyze([(0, A with { SpeedMps = 0 }), (200, B)]);
        check(stopped.BrakeShare == null && stopped.MovingMs == 0, "parking excluded");
        var pair = DrivingEngine.Analyze([(0, A with { Throttle = .6 }), (100, B with { Throttle = 0 }), (200, B)]);
        check(pair.OverlapShare == .5 && pair.CoastShare == .5, "overlap and coast");
        var micro = DrivingEngine.Analyze([(0, A), (50, B), (200, B)]);
        check(micro.BrakeEvents == 0 && micro.BrakeShare == .25, "short brake not counted as sustained");

        var root = Path.Combine(dir, "rally");
        var reports = Path.Combine(root, "reports", "training");
        var data = Path.Combine(root, "data");
        var name = "2026-01-01T00-00-00.000Z-abcd1234";
        var run = Path.Combine(data, name);
        Directory.CreateDirectory(reports); Directory.CreateDirectory(run);
        var csv = Path.Combine(run, "samples.csv");
        File.WriteAllText(csv, "t,kmh,brake\n0,36,1\n0.2,72,0\n");
        File.WriteAllText(Path.Combine(run, "driver.txt"), "b");
        File.WriteAllText(Path.Combine(run, "style.json"), """{"guess":"a"}""");
        var meta = Path.Combine(run, "run.json");
        File.WriteAllText(meta, """{"start":10,"frames":2}""");
        var bridge = new RallyBridge(reports);
        check(bridge.Scan(new Dictionary<string, Drive>()).Deferred == 1, "open run deferred");
        File.WriteAllText(meta, """{"start":10,"frames":2,"reason":"idle"}""");
        File.WriteAllText(Path.Combine(reports, "runs.json"), JsonSerializer.Serialize(new[] { new { start = 10, name, stageName = "A", context = "car/dry", complete = true } }));
        var before = File.GetLastWriteTimeUtc(csv);
        var scan = bridge.Scan(new Dictionary<string, Drive>());
        var r = scan.Runs.Single();
        check(r.Confirmed == "b" && r.Suggestion == null && r.Route == "A", "confirmed label wins and route joined by identity");
        var book = new DriverBook();
        book.Runs.Add(r.Key, r);
        book.Assign(r.Key, "a");
        var again = bridge.Scan(book.Runs);
        check(again.Analyzed == 0 && book.Owner(again.Runs.Single()) == "a" && File.GetLastWriteTimeUtc(csv) == before && File.ReadAllText(Path.Combine(run, "driver.txt")) == "b", "cached bridge and local correction only");
        book.Assign(r.Key, null);
        check(book.Owner(r) == "b", "restore source label");
        File.WriteAllText(Path.Combine(run, "driver.txt"), "?");
        var guess = bridge.Scan(book.Runs).Runs.Single();
        check(book.Owner(guess) == "?" && guess.Suggestion == "a", "prediction not a confirmed driver");
        var other = r with { Game = "2", Key = "second", Started = 20 };
        book.Runs.Add(other.Key, other);
        check(book.History("b", null).Count() == 2 && !book.Baseline(other).Any(), "shared identity but per-game baseline");
        check(book.Baseline(other with { Game = r.Game }).Count() == 1 && !book.Baseline(other with { Game = r.Game, Context = null }).Any(), "strict context baseline");
        book.Edit(null, "C", "goal"); book.Edit("a", "Alex", "control"); book.Assign(r.Key, "a");
        var path = Path.Combine(dir, "profiles", "drivers.json"); book.Save(path); book.Save(path);
        var loaded = DriverBook.Load(path);
        check(loaded.Owner(r) == "a" && loaded.Drivers.Count == 3 && loaded.Drivers[0].Goal == "control" && File.Exists(path + ".bak"), "atomic player persistence and backup");
        var standard = Path.Combine(dir, "standard.csv");
        File.WriteAllText(standard, "time_ms,speed_mps,brake\n0,10,1\n200,20,0\n");
        var g = new Game("2", "test", "", 0, 0);
        var drive = DriveImport.Read(standard, g, "A", "car/dry");
        check(drive.Stats == r.Stats && drive.Key == DriveImport.Read(standard, g, "A", "other").Key, "standard adapter equivalence and repeat import");
        var status = Path.Combine(data, "status.json");
        File.WriteAllText(status, JsonSerializer.Serialize(new { active = true, current = true, at = 10000, dir = run, last = new { start = 10 } }));
        File.WriteAllText(csv, "received_ms,clock,t,d,progress,x,y,z,kmh,gas,steer,brake,clutch,gear,lat,lon,rpm,lap,m\n9900,0,2,20,1,0,0,0,72,1,0,0,0,1,0,0,0,0,1000\npartial");
        check(bridge.Pulse(10000).Sample?.SpeedMps == 20 && bridge.Pulse(18000).Start == null, "heartbeat freshness and partial tail");
        File.WriteAllText(status, "{");
        check(bridge.Pulse(10000).Start == null, "partial status ignored");
    }
}
