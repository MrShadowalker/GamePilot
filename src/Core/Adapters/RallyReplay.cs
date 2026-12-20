using GamePilot.Core.Domains.Driving;
using GamePilot.Sdk;
namespace GamePilot.Core.Adapters;

public static class RallyReplay
{
    public static DrivingSummary Analyze(TextReader input)
    {
        var bus = new SessionBus("690790");
        var source = new Manifest("RallyCsv", "Rally CSV", "", 2, "session", Provides: [Topics.Driving]);
        var speed = new Manifest("Speed", "Speed", "", 2, "session", Requires: [Topics.Driving]);
        var brake = speed with { Id = "Brake" };
        var lease = bus.Attach(source.Id);
        var summary = new DrivingSummary();
        foreach (var (ms, sample) in RallyCsv.Read(input))
        {
            var quality = sample is { SpeedMps: not null, Throttle: not null, Brake: not null, Steering: not null, StagePositionM: not null }
                ? SampleQuality.Measured : SampleQuality.Partial;
            bus.Publish(source, lease, [Signal.From(Topics.Driving, sample, quality)], ms);
            summary.ObserveSpeed(bus.Read(speed)!);
            summary.ObserveBrake(bus.Read(brake)!);
        }
        if (summary.Frames == 0) throw new InvalidDataException("没有样本。");
        return summary;
    }
}
