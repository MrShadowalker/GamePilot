using System.Diagnostics;
using System.Text.Json;
using GamePilot.Sdk;
namespace GamePilot.Core;

// Each game owns one latest-value cache. No I/O or client code runs under the lock.
public sealed class SessionBus(string gameId)
{
    readonly Guid id = Guid.NewGuid();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Dictionary<string, Frame> frames = [];
    readonly Dictionary<string, Guid> leases = [];
    readonly object gate = new();
    long sequence;
    readonly DateTimeOffset started = DateTimeOffset.Now;

    public Guid Attach(string source)
    {
        lock (gate)
        {
            if (leases.ContainsKey(source)) throw new InvalidOperationException("Duplicate source");
            return leases[source] = Guid.NewGuid();
        }
    }

    public void Detach(string source, Guid lease)
    {
        lock (gate)
        {
            if (!leases.TryGetValue(source, out var current) || lease != current) return;
            leases.Remove(source);
            Clear(source);
        }
    }
    void Clear(string source)
    {
        foreach (var key in frames.Where(x => x.Value.Source == source).Select(x => x.Key).ToList()) frames.Remove(key);
    }

    public void Publish(Manifest m, Guid lease, Signal[] signals, long? replayMs = null)
    {
        if (!CapabilityPlan.Valid(m) || m.Api != 2 || signals == null || signals.Length > (m.Provides?.Length ?? 0) ||
            signals.Any(x => x == null || !(m.Provides ?? []).Contains(x.Topic) || x.Topic.StartsWith("core.") ||
                x.Value.ValueKind != JsonValueKind.Object || !Enum.IsDefined(x.Quality) ||
                x.Topic == Topics.Driving && x.Value.Deserialize<DrivingSample>()?.Valid != true) ||
            signals.Select(x => x.Topic).Distinct().Count() != signals.Length) throw new InvalidDataException("Invalid signal");
        lock (gate)
        {
            if (!leases.TryGetValue(m.Id, out var current) || current != lease) return;
            var ms = replayMs ?? clock.ElapsedMilliseconds;
            if (ms < 0 || signals.Any(s => frames.TryGetValue(s.Topic, out var previous) &&
                (previous.Source != m.Id || previous.ElapsedMs > ms))) throw new InvalidDataException("Invalid source or time");
            Clear(m.Id);
            foreach (var signal in signals) frames[signal.Topic] = new(1, gameId, id, m.Id, ++sequence, ms, signal);
        }
    }
    public Snapshot? Read(Manifest receiver)
    {
        lock (gate)
        {
            long now = clock.ElapsedMilliseconds;
            if (!frames.TryGetValue(Topics.Clock, out var tick) || tick.ElapsedMs / 1000 != now / 1000)
                frames[Topics.Clock] = new(1, gameId, id, "$host", ++sequence, now,
                    Signal.From(Topics.Clock, new SessionClock(now, started.AddMilliseconds(now).ToLocalTime())));
            if (!(receiver.Requires ?? []).All(frames.ContainsKey)) return null;
            return new((receiver.Requires ?? []).Concat(receiver.Optional ?? []).Where(frames.ContainsKey).Select(t => frames[t]).ToArray());
        }
    }
}
