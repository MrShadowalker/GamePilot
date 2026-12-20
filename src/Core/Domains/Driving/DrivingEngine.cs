using GamePilot.Sdk;

namespace GamePilot.Core.Domains.Driving;

public sealed record DrivingMetrics(long Frames, long DurationMs, long CoveredMs, int Gaps,
    double? TopKmh, double? AverageKmh, double? BrakeShare, double? ThrottleShare,
    double? CoastShare, double? OverlapShare, double? SteeringRate,
    int? BrakeEvents, long BrakeKnownMs, long MovingMs)
{
    public double? Coverage => DurationMs > 0 ? (double)CoveredMs / DurationMs : null;
}

// Time-weighted, zero-order hold. Each channel has its own validity denominator.
public static class DrivingEngine
{
    public const int Version = 1;
    public const int GapMs = 500;
    sealed class Mean
    {
        public long Known;
        double total;
        public void Add(double? value, long dt)
        {
            if (value is not double v) return;
            total += dt * v; Known += dt;
        }
        public double? Value => Known > 0 ? total / Known : null;
    }

    public static DrivingMetrics Analyze(IEnumerable<(long Ms, DrivingSample Sample)> stream)
    {
        var speed = new Mean(); var brake = new Mean(); var throttle = new Mean();
        var coast = new Mean(); var overlap = new Mean(); var steering = new Mean();
        long frames = 0, start = 0, last = 0, covered = 0, moving = 0;
        int gaps = 0, events = 0;
        double? max = null;
        DrivingSample? prior = null;
        long braking = 0;
        bool counted = false;
        foreach (var (ms, s) in stream)
        {
            if (ms < last || s is null || !s.Valid) throw new InvalidDataException("驾驶样本时间倒退或数值越界。");
            if (s.SpeedMps is double v) max = Math.Max(max ?? 0, v);
            if (frames++ == 0) start = ms;
            long dt = ms - last;
            if (dt > GapMs) { gaps++; braking = 0; counted = false; }
            else if (dt > 0 && prior != null)
            {
                covered += dt;
                speed.Add(prior.SpeedMps, dt);
                if (prior.SpeedMps >= 2)
                {
                    moving += dt;
                    if (prior.Brake is double b)
                    {
                        brake.Add(b > 0.05 ? 1 : 0, dt);
                        if (b > 0.05)
                        {
                            braking += dt;
                            if (!counted && braking >= 150) { events++; counted = true; }
                        }
                        else { braking = 0; counted = false; }
                    }
                    else { braking = 0; counted = false; }
                    if (prior.Throttle is double t) throttle.Add(t > 0.05 ? 1 : 0, dt);
                    if (prior.Brake != null && prior.Throttle != null)
                    {
                        coast.Add(prior.Brake <= 0.05 && prior.Throttle <= 0.05 ? 1 : 0, dt);
                        overlap.Add(prior.Brake > 0.05 && prior.Throttle > 0.05 ? 1 : 0, dt);
                    }
                    if (prior.Steering is double a && s.Steering is double z) steering.Add(Math.Abs(z - a) * 1000 / dt, dt);
                }
                else { braking = 0; counted = false; }
            }
            prior = s; last = ms;
        }
        if (frames < 2 || covered == 0) throw new InvalidDataException("没有连续有效的驾驶区间。");
        return new(frames, last - start, covered, gaps, max * 3.6, speed.Value * 3.6, brake.Value, throttle.Value,
            coast.Value, overlap.Value, steering.Value, brake.Known == 0 ? null : events, brake.Known, moving);
    }
}
