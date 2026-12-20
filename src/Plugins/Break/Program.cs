using GamePilot.Sdk;

return SnapshotWorker.Run(batch =>
{
    var clock = batch.Get<SessionClock>(Topics.Clock) ?? throw new InvalidDataException();
    var elapsed = batch.Get<Elapsed>("activity.elapsed");
    var ms = elapsed is { ElapsedMs: >= 0 } && clock.ElapsedMs - elapsed.ElapsedMs is >= 0 and < 1500 ? elapsed.ElapsedMs : clock.ElapsedMs;
    var left = 2700 - (int)(ms / 1000 % 3000);
    var value = left > 0 ? $"{left / 60:00}:{left % 60:00} 后" : "请休息 " + TimeSpan.FromSeconds(300 + left).ToString(@"mm\:ss");
    return new(new(2, "休息", [new("休息", value)]), [Signal.From("wellbeing.break", new { Resting = left <= 0, SecondsRemaining = left > 0 ? left : 300 + left }, SampleQuality.Derived)]);
});
record Elapsed(long ElapsedMs);
