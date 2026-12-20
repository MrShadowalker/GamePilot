using GamePilot.Core;
using System.Diagnostics;

try
{
    using var gate = new Mutex(false,InstallState.UpgradeGate);
    try { if (!gate.WaitOne(0)) return; } catch (AbandonedMutexException) { }
    try
    {
        var install = new InstallState(InstallState.Programs, Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"GamePilot"));
        bool recovery = false;
        if (install.Read().Trial != null)
        {
            if (Mutex.TryOpenExisting(InstallState.ClientGate,out var running)) { running.Dispose(); return; }
            recovery = install.Recover();
        }
        var exe = install.Read().Active;
        var start = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var arg in args.Where(x => x is "--tray" or "--driving" or "--stats" or "--hidden-achievements"))
            start.ArgumentList.Add(arg);
        if (recovery) start.ArgumentList.Add("--rollback");
        Process.Start(start)?.Dispose();
    }
    finally { gate.ReleaseMutex(); }
}
catch (Exception e) { MessageBox.Show(e.Message,"GamePilot · 启动与恢复"); }
