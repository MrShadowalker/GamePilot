namespace GamePilot.Core.Analytics;

public sealed class SeriesSummary
{
    public long Count { get; private set; }
    public double? Maximum { get; private set; }
    public double? Mean { get; private set; }

    public void Add(double? value)
    {
        if (value is not double x) return;
        if (!double.IsFinite(x)) throw new InvalidDataException();
        Count++;
        Maximum = Math.Max(Maximum ?? x, x);
        var average = Mean ?? 0;
        Mean = average + (x - average) / Count;
    }
}
