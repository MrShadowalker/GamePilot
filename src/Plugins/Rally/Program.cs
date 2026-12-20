using GamePilot.Sdk;
using System.Text.Json;
return Worker.Run(q =>
{
    if (!File.Exists(q.Report)) return new(1, "未找到训练报告，可在设置中指定目录", []);
    using var data = JsonDocument.Parse(File.ReadAllBytes(q.Report));
    var runs = data.RootElement.EnumerateArray().Where(x => x.TryGetProperty("complete", out var c) && c.ValueKind == JsonValueKind.True)
        .OrderByDescending(x => x.GetProperty("start").GetInt64()).ToList();
    if (runs.Count == 0) return new(1, "还没有完赛记录", []);
    var last = runs.First();
    var t = TimeSpan.FromSeconds(last.GetProperty("time").GetDouble());
    return new(1, $"{runs.Count} 次完赛    ·    {runs.Sum(x => x.GetProperty("distance").GetDouble()) / 1000:N1} km",
      [new("最近完赛",last.GetProperty("stage").GetString()??"未知赛段"),
       new("赛段用时",$"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds/10:00}"),
       new("赛段里程",$"{last.GetProperty("distance").GetDouble()/1000:N2} km")]);
});
