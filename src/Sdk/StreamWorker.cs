using System.Text.Json;
using System.Diagnostics;
namespace GamePilot.Sdk;
public static class StreamWorker
{
    public static async Task<int> Run(Func<TimeSpan, Metric> read)
    {
        Console.InputEncoding = Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        var input = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(input)) return 0;
        if (JsonSerializer.Deserialize<Query>(input) is not { Api: 1, Games.Length: 1 }) return 2;
        var clock = Stopwatch.StartNew();
        var stop = Task.Run(() => Console.ReadLine());
        do
        {
            var value = read(clock.Elapsed);
            Console.WriteLine(JsonSerializer.Serialize(new Result(1, value.Label, [value])));
        } while (await Task.WhenAny(stop, Task.Delay(1000)) != stop);
        return 0;
    }
}
