namespace GamePilot.Sdk;

public sealed record DrivingSample(double? SpeedMps, double? Throttle, double? Brake,
    double? Steering, double? StagePositionM)
{
    public bool Valid => Positive(SpeedMps) && (StagePositionM is null || double.IsFinite(StagePositionM.Value)) &&
        Pedal(Throttle) && Pedal(Brake) && Steering is null or >= -1 and <= 1;
    static bool Positive(double? x) => x == null || (x >= 0 && double.IsFinite(x.Value));
    static bool Pedal(double? x) => x is null or >= 0 and <= 1;
}
