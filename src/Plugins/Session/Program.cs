using GamePilot.Sdk;
using System.Text.Json;
using System.Diagnostics;
Console.InputEncoding = Console.OutputEncoding = new System.Text.UTF8Encoding(false);
var request = Console.ReadLine(); if (string.IsNullOrWhiteSpace(request)) return 0;
if (JsonSerializer.Deserialize<Query>(request) is not { Api: 1, Games.Length: 1 }) return 2;
var clock = Stopwatch.StartNew();
var end = Task.Run(() => Console.ReadLine());
do
{
    var t = clock.Elapsed;
    Console.WriteLine(JsonSerializer.Serialize(new Result(1, "本次游玩", [new("时长", $"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}"), new("时间", DateTime.Now.ToString("HH:mm"))])));
} while (await Task.WhenAny(end, Task.Delay(1000)) != end);
return 0;
