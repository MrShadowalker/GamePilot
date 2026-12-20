namespace GamePilot;

static class UpdateHandoff
{
    public static readonly string Cache = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData),"GamePilot","updates");

    public static Process Launch(string exe, params string[] args)
    {
        var start = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new IOException("启动失败。");
    }
    static string Signal(string id) => @"Local\GamePilot.Update." + Guid.ParseExact(id,"N").ToString("N");
    public static void Ready(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--updated")
        {
            using var signal = EventWaitHandle.OpenExisting(Signal(args[1]));
            signal.Set();
        }
    }
    public static void Start(string exe, bool tray)
    {
        string id = Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false,EventResetMode.AutoReset,Signal(id));
        using var installer = Launch(exe,"--apply",Environment.ProcessId.ToString(),id,tray ? "--tray" : "--show");
        if (!ready.WaitOne(10000)) throw new IOException("更新助手未就绪。");
    }
    public static int Run(string[] args)
    {
        try
        {
            var source = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            if (!Path.GetFullPath(source).StartsWith(Cache + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                return 1;
            using var parent = Process.GetProcessById(int.Parse(args[1]));
            var exe = parent.MainModule!.FileName!;
            var target = Path.GetDirectoryName(exe)!;
            if (Path.GetFileName(exe) != "GamePilot.exe" || !File.Exists(Path.Combine(target,"GamePilot.Core.dll"))
                || source.StartsWith(target + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) return 1;
            using var ready = EventWaitHandle.OpenExisting(Signal(args[2]));
            ready.Set();
            if (!parent.WaitForExit(30000)) return 1;
            string db = Path.Combine(Program.DataRoot,LocalStore.Filename);
            string databaseCopy = Path.Combine(Directory.GetParent(source)!.FullName,"previous.sqlite");
            try
            {
                File.Copy(db,databaseCopy);
                PackageSwap.Apply(source,target,() =>
                {
                    var id = Guid.NewGuid().ToString("N");
                    using var started = new EventWaitHandle(false,EventResetMode.AutoReset,Signal(id));
                    using var child = Launch(exe,"--updated",id,args[3]);
                    for (int i = 0; i < 120 && !child.HasExited; i++)
                        if (started.WaitOne(500)) return true;
                    if (!child.HasExited) { child.Kill(); child.WaitForExit(); }
                    return false;
                });
            }
            catch
            {
                if (File.Exists(databaseCopy))
                {
                    string copy = databaseCopy + ".tmp";
                    File.Copy(databaseCopy,copy);
                    File.Move(copy,db,true);
                }
                Launch(exe,"--rollback",args[3]).Dispose();
                throw;
            }
            return 0;
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(Cache);
            File.WriteAllText(Path.Combine(Cache,"last-error.txt"),ex.Message);
            return 1;
        }
    }
}
