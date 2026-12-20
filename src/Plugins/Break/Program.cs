using GamePilot.Sdk;
return await StreamWorker.Run(t =>
{
    var left = 2700 - (int)t.TotalSeconds % 3000;
    return new("休息", left > 0 ? $"{left / 60:00}:{left % 60:00} 后" : "请休息 " + TimeSpan.FromSeconds(300 + left).ToString(@"mm\:ss"));
});
