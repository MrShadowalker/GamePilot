using GamePilot.Core;
using GamePilot.Sdk;
using System.Text.Json;
if (args[0] == "--interrupt") { UpgradeChecks.Interrupt(args[1],args[2],args[3],bool.Parse(args[4])); return; }
if(args is ["--package-smoke",var folder,var fingerprint]){await PluginInstallChecks.Smoke(folder,fingerprint);return;}
if (args[0] == "--players") { await PlayerChecks.Run(Path.GetFullPath(args[1])); return; }
if (args[0] == "--dummy") { Console.ReadLine(); return; }
var output = Path.GetFullPath(args[0]);
if (args.Length > 1) { foreach (var file in args.Skip(1)) { using var reader = File.OpenText(file); var report = GamePilot.Core.Adapters.RallyReplay.Analyze(reader); Console.WriteLine($"Replay {report.Frames} rows, speed {report.SpeedMps.Count}, brake {report.Brake.Count}"); } }
var dir = Path.Combine(Path.GetTempPath(), "GamePilot-Test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
var tests = 0;
void Check(bool ok, string what)
{
    if (!ok) throw new Exception(what);
    Console.WriteLine("PASS " + what); tests++;
}
try
{
    if (OperatingSystem.IsWindows())
    {
        PluginPolicyChecks.Run(dir,Check);
        PluginInstallChecks.Run(dir,Check);
        await MarketChecks.Run(dir,Check);
        await UsageChecks.Run(dir,Check);
        MaintenanceTests.Run(dir,output,Check);
    }
    Check(GuideBook.Load("../123") == null && GuideBook.Load("0") == null, "Unknown guide");
    var books = GuideBook.AppIds.Select(id => GuideBook.Load(id)!).ToList();
    Check(books.Count >= 19 && books.Sum(b => b.Tips.Count) >= 1809 &&
        books.All(b => b.Sources.Length > 0 && b.Sources.All(s => Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == "https") &&
            b.Tips.Count > 0 && b.Tips.All(t => t.Key.Length > 0 && t.Value.Any(c => c is >= '一' and <= '龥'))), "Embedded Chinese guides");
    Check(GuideBook.Load("690790")!.Tips["1"] != GuideBook.Load("1849250")!.Tips["1"], "Per-game keys");
    var art = Path.Combine(dir, "appcache", "librarycache");
    string leaf = Path.Combine(art, "123", "hash");
    Directory.CreateDirectory(leaf);
    foreach (var name in new[] { "header.jpg", "header_schinese.jpg", "library_capsule.jpg", "library_hero_blur.jpg", "library_hero.png", "logo.png" })
        File.WriteAllText(Path.Combine(leaf, name), "");
    string[] Art(bool hero) => Library.ArtworkCandidates(dir, "123", hero).Select(x => Path.GetFileName(x)).ToArray();
    Check(Art(false).SequenceEqual(["header_schinese.jpg","header.jpg","library_hero.png","library_capsule.jpg"]), "localized header fallback without blurred files or logos");
    Check(Art(true)[0] == "library_hero.png", "hero art remains landscape");
    File.WriteAllText(Path.Combine(art, "123_library_header.jpg"), "");
    Check(Art(false)[0] == "123_library_header.jpg", "legacy horizontal cover before generic header");
    Check(!Library.ArtworkCandidates(dir, "124", false).Any(), "never borrow another game cover");
    var prefsPath = Path.Combine(dir, "settings.json");
    var prefs = Preferences.Load(prefsPath);
    Check(prefs.Tray && prefs.Manual.Count == 0, "clean state");
    prefs.Manual.Add(new("local-test", "manual", "C:\\Games\\Fake.exe", 0, 0, false, true));
    prefs.Stars.Add("123"); prefs.Tray = false; prefs.Disabled.Add("Rally"); prefs.Save(prefsPath);
    var loaded = Preferences.Load(prefsPath);
    Check(!loaded.Tray && loaded.Manual.Count == 1 && loaded.Stars.Contains("123") && loaded.Disabled.Contains("Rally"), "preferences round trip");
    var apps = Path.Combine(dir, "steamapps"); Directory.CreateDirectory(Path.Combine(apps, "common", "Example"));
    File.WriteAllText(Path.Combine(apps, "appmanifest_123.acf"), """
 "AppState" { "appid" "123" "name" "示例" "installdir" "Example" "StateFlags" "4" "LastPlayed" "34" "SizeOnDisk" "2147483648" }
 """);
    File.WriteAllText(Path.Combine(apps, "appmanifest_456.acf"), "broken");
    var games = Library.Scan(dir, loaded.Manual);
    Check(games.Count == 2 && games.First().Name == "示例", "manifest discovery and malformed input");
    var plugins = PluginFixtures.Discover(Path.Combine(output, "plugins"));
    Check(plugins.Count == 3, "manifest discovery");
    Check(plugins.Where(p => p.Info.Scope != "session" && !loaded.Disabled.Contains(p.Info.Id)).Single().Info.Id == "Storage", "disable filter");
    var storage = plugins.First(p => p.Info.Id == "Storage");
    var rally = plugins.First(p => p.Info.Id == "Rally");
    var result = await Plugins.Run(storage, games, "", default);
    Check(result.Metrics.Length == 1 && result.Metrics[0].Label == "示例", "isolated library worker");
    var file = Path.Combine(dir, "test.json");
    Check((await Plugins.Run(rally, games, file, default)).Metrics.Length == 0, "report absent");
    File.WriteAllText(file, """[{"stage":"A","start":2,"time":75,"distance":5000,"complete":true},{"complete":false}]""");
    var before = File.GetLastWriteTimeUtc(file);
    Check((await Plugins.Run(rally, games, file, default)).Metrics[1].Value == "01:15.00", "report calculation");
    Check(before == File.GetLastWriteTimeUtc(file), "worker did not write report");
    File.WriteAllText(file, "invalid");
    try { await Plugins.Run(rally, games, file, default); throw new Exception("accepted invalid data"); } catch (InvalidDataException) { Check(true, "failed worker isolated"); }
    Check((await Plugins.Run(storage, games, file, default)).Api == 1, "another worker succeeds after failure");
    try { await Plugins.Run(storage, games, file, new CancellationToken(true)); throw new Exception("missed cancellation"); } catch (OperationCanceledException) { Check(true, "cancellation"); }
    var bad = Path.Combine(dir, "bad"); Directory.CreateDirectory(bad);
    File.WriteAllText(Path.Combine(bad, "plugin.json"), JsonSerializer.Serialize(new Manifest("bad", "bad", "bad", 2, "report")));
    File.WriteAllText(Path.Combine(bad, "GamePilot.bad.exe"), "");
    Check(PluginFixtures.Discover(dir).Count == 0, "unsupported protocol rejected");
    var session = plugins.Single(p => p.Info.Scope == "session");
    var fake = new Game("local-demo", "Demo", Environment.ProcessPath!, 0, 0, true, true);
    var same = fake with { Id = "local-other", Folder = Path.Combine(dir, Path.GetFileName(fake.Folder)) };
    Check(Detect.Running([fake, same]).SetEquals([fake.Id]), "active test process by absolute path, same-name excluded");
    Check(Detect.Matches(games[0], Path.Combine(games[0].Folder, "bin", "demo.exe")) && !Detect.Matches(games[0], games[0].Folder + "2\\demo.exe"), "Steam directory boundary");
    var dirt = games[0] with { Id = "690790" };
    Check(!Detect.Show(dirt, prefs) && Detect.Show(fake, prefs), "Rally Pilot HUD reserved");
    prefs.For(dirt.Id).Hud = true; prefs.Hud.Alpha = 30; prefs.For(same.Id).Off.Add("Session"); prefs.Save(prefsPath);
    var opt = Preferences.Load(prefsPath);
    Check(Detect.Show(dirt, opt) && opt.Hud.Alpha == 30 && opt.For(same.Id).Off.Contains("Session"), "per-game settings saved");
    opt.Hud.Enabled = false;
    Check(!Detect.Show(dirt, opt), "master switch wins");
    using (var live = new Sessions())
    {
        live.Sync([fake, same], plugins, opt);
        Check(live.Count == 1, "automatic session and game exclusion");
        for (int i = 0; i < 60 && live.Data(fake.Id, "Session") == null; i++) await Task.Delay(50);
        var first = live.Data(fake.Id, "Session");
        Check(first?.Metrics.Length == 2, "real plugin started");
        live.Sync([fake, same], plugins, opt);
        await Task.Delay(1250);
        Check(live.Data(fake.Id, "Session") is { } update && update.Metrics.First().Value != first!.Metrics.First().Value, "session retained and ticking");
        opt.For(same.Id).Off.Clear();
        live.Sync([fake, same], plugins, opt);
        Check(live.Count == 2, "two games independent");
        live.Sync([fake with { Running = false }, same], plugins, opt);
        Check(live.Count == 1 && live.Data(fake.Id, "Session") == null, "game exit detaches only its own plugin");
        live.Sync([same], [], opt); Check(live.Count == 0, "plugin disable stops session");
        live.Sync([fake], [session with { Info = session.Info with { GameIds = ["690790"] } }], opt); Check(live.Count == 0, "target game allowlist");
        opt.Detect = false; live.Sync([fake], plugins, opt); Check(live.Count == 0, "detection off");
    }
    var dummy = fake with { Folder = Path.Combine(dir, "DummyGame.exe"), Running = false };
    File.Copy(Environment.ProcessPath!, dummy.Folder); foreach (var f in Directory.GetFiles(AppContext.BaseDirectory).Where(f => f.EndsWith(".json") || f.EndsWith(".dll"))) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)));
    using (var live = new Sessions())
    using (var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dummy.Folder, "--dummy") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true })!)
    {
        void Poll() { live.Sync([dummy with { Running = Detect.Running([dummy]).Contains(dummy.Id) }], plugins, prefs); }
        Poll(); for (int i = 0; i < 60 && live.Data(dummy.Id, "Session") == null; i++) await Task.Delay(50);
        Check(live.Data(dummy.Id, "Session") != null, "detect child process and start session");
        proc.StandardInput.Close(); await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Poll(); Check(live.Count == 0, "observed exit stops session");
    }
    await ArchitectureChecks.Run(output, Check);
    await DrivingChecks.Run(dir, output, Check);
    CatalogChecks.Run(dir, Check);
    await ActivityChecks.Run(dir, output, Check);
    Console.WriteLine($"{tests} checks passed");
}
finally { Directory.Delete(dir, true); }
