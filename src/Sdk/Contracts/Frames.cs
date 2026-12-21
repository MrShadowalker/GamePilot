using System.Text.Json;
namespace GamePilot.Sdk;

public static class Topics
{
    public const string Clock = "core.session";
    public const string Driving = "driving.telemetry";
}

public sealed record SessionClock(long ElapsedMs, DateTimeOffset LocalTime);
public enum SampleQuality { Measured, Derived, Partial }
public sealed record Signal(string Topic, JsonElement Value, SampleQuality Quality = SampleQuality.Measured)
{
    public static Signal From<T>(string topic, T value, SampleQuality quality = SampleQuality.Measured)
        => new(topic, JsonSerializer.SerializeToElement(value), quality);
}
public sealed record Frame(int Version, string GameId, Guid SessionId, string Source,
    long Sequence, long ElapsedMs, Signal Data);
public sealed record Snapshot(Frame[] Frames)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PlayerContext? Player {get;init;}
    public T? Get<T>(string topic) where T : class =>
        Frames.FirstOrDefault(x => x.Data.Topic == topic)?.Data.Value.Deserialize<T>();
}
public sealed record Reply(Result Display, Signal[] Outputs);

public static class SnapshotWorker
{
    public static int Run(Func<Snapshot, Reply> process)
    {
        Console.InputEncoding = Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        var request = Console.ReadLine();
        if (request == null) return 0;
        if (JsonSerializer.Deserialize<Query>(request) is not { Api: 2, Games.Length: 1 }) return 2;
        while (Console.ReadLine() is string line)
        {
            var batch = JsonSerializer.Deserialize<Snapshot>(line) ?? throw new InvalidDataException();
            Console.WriteLine(JsonSerializer.Serialize(process(batch)));
        }
        return 0;
    }
}
