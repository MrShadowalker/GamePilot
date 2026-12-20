using GamePilot.Core.Adapters;
using GamePilot.Sdk;

return Worker.Run(q =>
{
    if (!File.Exists(q.Report)) return new(1, "未找到训练报告，可在设置中指定目录", []);
    var runs = RallyBridge.Reports(q.Report).Where(x => x.Complete).ToList();
    if (runs.Count == 0) return new(1, "还没有完赛记录", []);
    var last = runs.First();
    var t = TimeSpan.FromSeconds(last.Time);
    return new(1, $"{runs.Count} 次完赛    ·    {runs.Sum(x => x.Distance) / 1000:N1} km",
      [new("最近完赛",last.Route),
       new("赛段用时",$"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds/10:00}"),
       new("赛段里程",$"{last.Distance / 1000:N2} km")]);
});
