using GamePilot.Core.Analytics;
using GamePilot.Sdk;
namespace GamePilot.Core.Domains.Driving;

public sealed class DrivingSummary
{
    public SeriesSummary SpeedMps { get; } = new();
    public SeriesSummary Brake { get; } = new();
    public long Frames { get; private set; }
    public long BrakeActive { get; private set; }

    public void ObserveSpeed(Snapshot data)
    {
        var sample = data.Get<DrivingSample>(Topics.Driving) ?? throw new InvalidDataException();
        SpeedMps.Add(sample.SpeedMps);
        Frames++;
    }
    public void ObserveBrake(Snapshot data)
    {
        var sample = data.Get<DrivingSample>(Topics.Driving) ?? throw new InvalidDataException();
        Brake.Add(sample.Brake);
        if (sample.Brake > 0.05) BrakeActive++;
    }
}
