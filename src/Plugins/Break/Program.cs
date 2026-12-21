using GamePilot.Sdk;

return SnapshotWorker.Run(batch =>
{
    var clock = batch.Get<SessionClock>(Topics.Clock) ?? throw new InvalidDataException();
    var elapsed = batch.Get<Elapsed>("activity.elapsed");
    var ms = elapsed is { ElapsedMs: >= 0 } && clock.ElapsedMs - elapsed.ElapsedMs is >= 0 and < 1500 ? elapsed.ElapsedMs : clock.ElapsedMs;
    var work=batch.Player?.Get("work") switch{"25"=>1500,"60"=>3600,_=>2700};
    var rest=batch.Player?.Get("rest") switch{"10"=>600,"15"=>900,_=>300};
    var left = work - (int)(ms / 1000 % (work+rest));
    var value = left > 0 ? $"{left / 60:00}:{left % 60:00} 后" : "请休息 " + TimeSpan.FromSeconds(rest + left).ToString(@"mm\:ss");
    return new(new(2, "休息", [new("休息", value)]), [Signal.From("wellbeing.break", new { Resting = left <= 0, SecondsRemaining = left > 0 ? left : rest + left }, SampleQuality.Derived)]);
});
record Elapsed(long ElapsedMs);
