namespace GamePilot;

partial class Shell
{
    readonly RallyRecorder recorder = new(Path.Combine(local, "rally-runtime.txt"));
}

// Only an explicit local installation can launch code. Report paths are data only.
internal sealed class RallyRecorder(string registration) : IDisposable
{
    Process? worker;
    int failures;
    DateTime retry;
    public string Label { get; private set; } = "";

    public void Sync(bool enabled)
    {
        try
        {
            if (!File.Exists(registration)) { Dispose(); Label = ""; return; }
            Label = " · 游戏启动时自动采集";
            if (!enabled || !GamePresent()) { Dispose(); failures = 0; retry = default; Label = enabled ? Label : " · 自动采集未启用"; return; }
            if (worker != null)
            {
                if (!worker.HasExited) { Label = " · 采集进程运行中"; return; }
                worker.Dispose();
                worker = null;
                failures++;
                retry = DateTime.UtcNow.AddSeconds(4);
            }
            if (failures >= 3 || DateTime.UtcNow < retry)
            {
                Label = failures >= 3 ? " · 采集启动失败，请检查端口和安装" : " · 等待重试";
                return;
            }
            var root = File.ReadAllText(registration).Trim();
            var node = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
            if (!Path.IsPathFullyQualified(root) || !File.Exists(node) ||
                !File.Exists(Path.Combine(root, "cli.mjs")) || !File.Exists(Path.Combine(root, "training-report.mjs")))
            { Label = " · 采集组件缺失"; return; }
            worker = Process.Start(new ProcessStartInfo(node)
            {
                WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, ArgumentList = { "cli.mjs", "record", "--gamepilot" }
            });
            Label = " · 正在启动采集";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        { Label = " · 无法启动采集"; }
    }

    static bool GamePresent()
    {
        using var host = Process.GetCurrentProcess();
        var found = false;
        foreach (var p in Process.GetProcessesByName("dirtrally2"))
            using (p) { if (!p.HasExited && p.SessionId == host.SessionId) found = true; }
        return found;
    }

    public void Dispose()
    {
        if (worker == null) return;
        // EOF asks our recorder to flush the stage, including when GamePilot exits.
        try { worker.StandardInput.Close(); } catch (IOException) { }
        worker.Dispose();
        worker = null;
    }
}
