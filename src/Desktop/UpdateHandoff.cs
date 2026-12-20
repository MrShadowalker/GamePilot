namespace GamePilot;

static class UpdateHandoff
{
    public static readonly InstallState Installation = new(InstallState.Programs,Program.DataRoot);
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
            Installation.Commit(Environment.ProcessPath!);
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
            using var gate = new Mutex(false,InstallState.UpgradeGate);
            try { if (!gate.WaitOne(0)) return 1; } catch (AbandonedMutexException) { }
            try
            {
                using var ready = EventWaitHandle.OpenExisting(Signal(args[2]));
                ready.Set();
                if (!parent.WaitForExit(30000)) return 1;
                var install = Installation;
                string candidate;
                try
                {
                    candidate = install.Prepare(source,ReleaseFeed.Current.ToString(),exe);
                    RedirectLinks(exe,install.Launcher);
                    if (Mutex.TryOpenExisting(InstallState.ClientGate,out var running))
                    {
                        running.Dispose();
                        return 1;
                    }
                    install.Begin(exe,candidate);
                    string id = Guid.NewGuid().ToString("N");
                    using var started = new EventWaitHandle(false,EventResetMode.AutoReset,Signal(id));
                    using var child = Launch(candidate,"--updated",id,args[3]);
                    for (int i = 0; i < 120 && !child.HasExited; i++)
                        if (started.WaitOne(500)) return 0;
                    if (install.Read().Trial == null) return 0;
                    if (!child.HasExited) { child.Kill(); child.WaitForExit(); }
                    throw new IOException("新版未确认启动，已回退。");
                }
                catch
                {
                    if (File.Exists(install.Launcher) && !Mutex.TryOpenExisting(InstallState.ClientGate,out _))
                        install.Recover();
                    Launch(exe,"--rollback",args[3]).Dispose();
                    throw;
                }
            }
            finally { gate.ReleaseMutex(); }
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(Cache);
            File.WriteAllText(Path.Combine(Cache,"last-error.txt"),ex.Message);
            return 1;
        }
    }

    static void RedirectLinks(string old,string launcher)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        var folder = new DirectoryInfo(Path.GetDirectoryName(old)!);
        var roots = new List<string> { folder.FullName, Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs) };
        if (folder.Parent?.Name == "releases" && folder.Parent.Parent?.Name == "artifacts" &&
            folder.Parent.Parent.Parent is { } project) roots.Add(project.FullName);
        foreach (var root in roots.Where(Directory.Exists))
        foreach (var name in new[]{"GamePilot.lnk","Rally Pilot.lnk"})
        {
            var path = Path.Combine(root,name);
            if (!File.Exists(path)) continue;
            dynamic link = shell.CreateShortcut(path);
            if (!old.Equals((string)link.TargetPath,StringComparison.OrdinalIgnoreCase)) continue;
            link.TargetPath = launcher;
            link.WorkingDirectory = Path.GetDirectoryName(launcher);
            link.IconLocation = launcher + ",0";
            link.Save();
        }
        string shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"GamePilot.lnk");
        if (!File.Exists(shortcut))
        {
            dynamic link = shell.CreateShortcut(shortcut);
            link.TargetPath = launcher;
            link.WorkingDirectory = Path.GetDirectoryName(launcher);
            link.Save();
        }
    }
}
