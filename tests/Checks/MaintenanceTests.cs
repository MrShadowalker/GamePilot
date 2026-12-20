using GamePilot.Core;
using GamePilot.Core.Activity;
using GamePilot.Sdk;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

static class MaintenanceTests
{
    public static void Run(string temp, string release, Action<bool,string> check)
    {
        static bool Fails(Action test)
        {
            try { test(); return false; }
            catch (Exception) { return true; }
        }
        var dir = Path.Combine(temp,"maintenance");
        Directory.CreateDirectory(dir);
        var settings = Path.Combine(dir,"settings.json");
        var plays = Path.Combine(dir,"playtime.json");
        File.WriteAllText(settings,"{");
        check(Fails(() => new LocalStore(dir)) && File.ReadAllText(settings) == "{","Invalid legacy input preserved");
        File.WriteAllText(settings,"""{"PinDriving":true,"Tray":false}""");
        var play = new Play("20","测试",new DateOnly(2024,1,1),Guid.NewGuid(),42);
        File.WriteAllText(plays,JsonSerializer.Serialize(new[]{play}));
        new DriverBook().Save(Path.Combine(dir,"driving","drivers.json"));
        var db = new LocalStore(dir);
        var before = db.Read();
        check(before.Settings.PinDriving && before.Settings.CheckUpdates && !before.Settings.Tray &&
            !before.Settings.InstallUpdates && before.Plays.Single() == play && before.Drivers.Drivers.Count == 2,"Migrate all legacy files");
        check(Directory.GetFiles(db.Backups,"*.gpbackup").Length == 1 && File.Exists(plays),"Migration backup");
        var backup = db.Backup();
        db.Save(new Preferences { PinAchievements = true });
        var book = db.Read().Drivers;
        book.Edit(null,"本地玩家","目标");
        db.Save(book);
        var other = new LocalStore(dir,true).Read();
        check(other.Settings.PinAchievements && other.Drivers.Drivers.Count == 3,"Read-only SQLite preview");
        File.WriteAllText(settings,"{}");
        check(new LocalStore(dir).Read().Settings.PinAchievements && db.Read().Plays.Count == 1,"No repeated import");
        var history = PlayHistory.Open(db);
        var now = new DateTimeOffset(2025,1,1,12,0,0,TimeSpan.Zero);
        Game[] live = [new Game("x","测试","",0,0) with { Running = true }];
        history.Update(live,now);
        history.Update(live,now.AddSeconds(5)); history.Flush();
        history.Update([],now.AddSeconds(9));
        check(db.Read().Plays.Sum(p => p.Seconds) == 51,"Update current session without duplication");
        check(Fails(() => db.Upsert([play with { Seconds = 77 }, play with { Seconds = -1 }])) &&
            db.Read().Plays.Sum(p => p.Seconds) == 51,"Rollback a failed batch");
        var bad = File.ReadAllBytes(backup); bad[^2] ^= 1;
        File.WriteAllBytes(backup+".corrupt",bad);
        check(Fails(() => db.Restore(backup+".corrupt")) && db.Read().Settings.PinAchievements,"Reject damaged backup");
        var safety = db.Restore(backup);
        check(db.Read().Settings.PinDriving && db.Read().Plays.Single() == play &&
            LocalStore.Inspect(safety).Drivers.Drivers.Count == 3,"Restore and preserve previous state");
        db.Restore(safety);
        check(db.Read().Plays.Count == 2,"Undo restore");
        var broken = Path.Combine(dir,"broken");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken,LocalStore.Filename),"broken");
        string old = LocalStore.Recover(broken,backup);
        check(File.ReadAllText(Path.Combine(old,"original.sqlite")) == "broken" &&
            new LocalStore(broken).Read().Plays.Single() == play,"Recover unreadable database");
        var from = Path.Combine(dir,"staged");
        var to = Path.Combine(dir,"installed");
        Directory.CreateDirectory(from); Directory.CreateDirectory(to);
        File.WriteAllText(Path.Combine(from,"new.txt"),"new");
        File.WriteAllText(Path.Combine(from,"replace.txt"),"changed");
        File.WriteAllText(Path.Combine(to,"replace.txt"),"original");
        check(Fails(() => PackageSwap.Apply(from,to,() => false)) &&
            File.ReadAllText(Path.Combine(to,"replace.txt")) == "original" && !File.Exists(Path.Combine(to,"new.txt")),"Failed launch rolls back");
        var fresh = Path.Combine(dir,"fresh");
        Directory.CreateDirectory(fresh);
        PackageSwap.Apply(from,fresh,() => true);
        check(File.Exists(Path.Combine(fresh,"new.txt")),"Install successful");
        var feed = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"stable.json"));
        check(ReleaseFeed.Verify(feed,"stable").Channel == "stable" &&
            Fails(() => ReleaseFeed.Verify(feed,"preview")),"Published channel signature");
        var tampered = JsonDocument.Parse(feed).RootElement;
        var changed = JsonSerializer.SerializeToUtf8Bytes(new {Payload=Convert.ToBase64String("{}"u8.ToArray()),
            Signature=tampered.GetProperty("Signature").GetString()});
        check(Fails(() => ReleaseFeed.Verify(changed,"stable")),"Reject tampered manifest");
        var zip = Path.Combine(dir,"release.zip");
        ZipFile.CreateFromDirectory(release,zip,CompressionLevel.Fastest,true);
        var info = new ReleaseInfo("stable",ReleaseFeed.Current.ToString(),"",new FileInfo(zip).Length,
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip))));
        check(File.Exists(ReleaseFeed.Stage(info,zip,dir)),"Stage actual desktop package");
        check(Fails(() => ReleaseFeed.VerifyZip(info with {Hash=new string('A',64)},zip)),"Reject invalid package hash");
        var invalid = Path.Combine(dir,"invalid.zip");
        using (var z = ZipFile.Open(invalid,ZipArchiveMode.Create)) z.CreateEntry("../unexpected.txt");
        check(Fails(() => ReleaseFeed.Stage(info with {Size=new FileInfo(invalid).Length,
            Hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(invalid)))},invalid,dir)),"Invalid archive rejected");
    }
}
