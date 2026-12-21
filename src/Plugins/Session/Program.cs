using GamePilot.Sdk;

return SnapshotWorker.Run(batch =>
{
    var clock = batch.Get<SessionClock>(Topics.Clock) ?? throw new InvalidDataException();
    var t = TimeSpan.FromMilliseconds(clock.ElapsedMs);
    var display = new Result(2, "本次游玩", [new("时长", $"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}"), new("时间", clock.LocalTime.ToString(batch.Player?.Get("clock")=="12h"?"hh:mm tt":"HH:mm",System.Globalization.CultureInfo.InvariantCulture))]);
    return new(display, [Signal.From("activity.elapsed", new { clock.ElapsedMs }, SampleQuality.Derived)]);
});
