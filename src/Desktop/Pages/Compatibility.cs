using GamePilot.Core.Adapters;
namespace GamePilot;
partial class Shell
{
    static string Describe(Manifest m)
    {
        var groups = (m.Domains ?? []).Select(d => d switch
        {
            "activity" => "游玩",
            "wellbeing" => "休息",
            "rally" => "拉力赛",
            "driving" => "驾驶",
            "library" => "游戏库",
            _ => d
        });
        return string.Join("   ·   ", new[] { m.Scope == "session" ? "会话" : "按需读取", "API " + m.Api }.Concat(groups));
    }
    static string StateText(Manifest m, CapabilityPlan plan, string state)
    {
        if (plan.Blocked.TryGetValue(m.Id, out var reason)) return reason;
        var absent = (m.Optional ?? []).Except(plan.Available).ToList();
        if (absent.Count != 0) return state + "   /   可选输入缺失 " + string.Join(", ", absent);
        return state + "   /   " + (m.Api == 1 ? "兼容模式" : "依赖已满足");
    }

    bool readingCsv;
    string csvNote = "从本地 samples.csv 读取，不写入游戏或个人档案。";
    async void InspectCsv()
    {
        if (readingCsv) return;
        var picker = new Microsoft.Win32.OpenFileDialog { Title = "选择 Rally Pilot 导出的 samples.csv", Filter = "遥测样本 (*.csv)|*.csv", CheckFileExists = true };
        if (picker.ShowDialog(this) != true) return;
        string file = picker.FileName;
        readingCsv = true;
        csvNote = "正在分析本地样本…"; Render();
        try
        {
            var summary = await Task.Run(() =>
            {
                using var stream = File.OpenRead(file);
                if (stream.Length > 64 * 1024 * 1024) throw new InvalidDataException("文件超过 64 MiB。");
                using var reader = new StreamReader(stream);
                return RallyReplay.Analyze(reader);
            });
            var speed = summary.SpeedMps.Maximum is double max ? $"{max * 3.6:F1} km/h" : "未知";
            var ratio = summary.Brake.Count > 0 ? $"{(double)summary.BrakeActive / summary.Brake.Count:P1}" : "未知";
            csvNote = $"{summary.Frames:N0} 帧   ·   最高速度 {speed}   ·   刹车输入超过 5% 的样本占比 {ratio}";
        }
        catch (Exception error) { csvNote = "读取失败 · " + error.Message; }
        finally { readingCsv = false; if (!closing && page == "游戏详情") Render(); }
    }
}
