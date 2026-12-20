using System.Diagnostics;
using System.Security.Cryptography;
using GamePilot.Core;

static class UpgradeChecks
{
    public static void Interrupt(string folder,string current,string candidate,bool commit)
    {
        var install = new InstallState(Path.Combine(folder,"programs"),folder);
        install.Begin(current,candidate);
        File.WriteAllText(Path.Combine(folder,"pilot.sqlite"),"simulated migration");
        if (commit) install.Commit(candidate);
        Environment.Exit(71);
    }
    public static void Run(string temp,string release,string package,Action<bool,string> check)
    {
        var folder = Directory.CreateDirectory(Path.Combine(temp,"power")).FullName;
        var db = Path.Combine(folder,"pilot.sqlite");
        File.WriteAllText(db,"original");
        string old = Path.Combine(folder,"legacy","GamePilot.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.WriteAllText(old,"previous");
        var plugin = Path.Combine(folder,"legacy","plugins","extra","user.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(plugin)!);
        File.WriteAllText(plugin,"keep");
        var root = Path.Combine(folder,"programs");
        var store = new InstallState(root,folder);
        var candidate = store.Prepare(release,ReleaseFeed.Current.ToString(),old);
        check(File.Exists(store.Launcher) && File.Exists(candidate) && store.Read().Active == old &&
            File.Exists(Path.Combine(Path.GetDirectoryName(candidate)!,"plugins","extra","user.txt")),"Stage alongside active version");
        void Cut(bool commit)
        {
            var cmd = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            foreach (string arg in new[]{"--interrupt",folder,old,candidate,commit.ToString()}) cmd.ArgumentList.Add(arg);
            using var other = Process.Start(cmd)!;
            check(other.WaitForExit(15000) && other.ExitCode == 71,"Interrupted at " + (commit ? "post-commit" : "first launch"));
        }
        Cut(false);
        File.WriteAllText(db+"-journal","interrupted");
        var after = new InstallState(root,folder);
        check(after.Recover() && after.Read().Active == old && File.ReadAllText(db) == "original" &&
            !File.Exists(db+"-journal") && File.ReadAllText(old) == "previous","Recover unconfirmed trial and database");
        check(!after.Recover(),"Recovery is idempotent");
        Cut(true);
        check(!after.Recover() && after.Read().Active == candidate && after.Read().Previous == old &&
            File.ReadAllText(db) == "simulated migration","Committed update survives restart");

        string cache = Directory.CreateDirectory(Path.Combine(temp,"update-cache")).FullName;
        string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(package)));
        string zip = Path.Combine(cache,hash+".partial");
        File.Copy(package,zip);
        var info = new ReleaseInfo("stable",ReleaseFeed.Current.ToString(),"",new FileInfo(zip).Length,hash);
        string extracted = ReleaseFeed.Stage(info,zip,cache);
        string modified = ReleaseFeed.Stage(info,zip,cache);
        File.AppendAllText(modified,"keep");
        string snapshot = Path.Combine(Directory.GetParent(Path.GetDirectoryName(extracted)!)!.FullName,"previous.sqlite");
        File.WriteAllText(snapshot,"personal");
        string paused = Path.Combine(cache,new string('0',64)+".partial");
        File.WriteAllText(paused,"unfinished");
        check(UpdateCache.Scan(cache,new Version(0,0,1),true).Bytes == 0 && File.Exists(zip),"Preserve future versions");
        var estimate = UpdateCache.Scan(cache,ReleaseFeed.Current,false);
        check(estimate.Bytes > info.Size && File.Exists(zip) && File.Exists(extracted),"Non-mutating cache estimate");
        var result = UpdateCache.Scan(cache,ReleaseFeed.Current,true);
        check(result.Bytes == estimate.Bytes && !File.Exists(extracted) && !File.Exists(zip) &&
            File.Exists(paused) && File.Exists(modified) && File.Exists(snapshot),"Only clear exact disposable cache");
    }
}
