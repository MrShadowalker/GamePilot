using System.Net;
using System.Net.Sockets;
using GamePilot.Core;
using GamePilot.Core.Adapters;
using GamePilot.Sdk;

static class LiveChecks
{
    static byte[] Packet(DrivingSource source, int n)
    {
        var b = new byte[source.Size];
        void Float(int offset, float v) => BitConverter.GetBytes(v).CopyTo(b, offset);
        if (source == DrivingSource.Wrc)
        {
            BitConverter.GetBytes((ulong)n).CopyTo(b, 0);
            Float(41, 20); Float(197, 1); Float(201, .5f); Float(209, -1);
            Float(217, n / 10f);
            BitConverter.GetBytes(n * 2d).CopyTo(b, 221);
            BitConverter.GetBytes(1500d).CopyTo(b, 229);
        }
        else
        {
            b[0] = 1;
            BitConverter.GetBytes(n * 100).CopyTo(b, 4);
            Float(256, 20);
            b[315] = 255; b[316] = 128; b[320] = 129;
        }
        return b;
    }
    public static async Task Run(string folder, Action<bool,string> check)
    {
        check(!DrivingSource.Supports(new Game("2215430","Action","",0,0)), "no driving controls on unrelated game");
        check(DrivingSource.Supports(DrivingSource.Wrc.Entry) && DrivingSource.Supports(DrivingSource.Horizon.Entry), "driving game capability");
        foreach (var source in new[] { DrivingSource.Wrc, DrivingSource.Horizon })
        {
            var files = new List<string>();
            using var sender = new UdpClient(AddressFamily.InterNetwork);
            int port;
            using (var stream = new DrivingCapture(source, folder, files.Add, 0))
            {
                port = stream.Port;
                var target = new IPEndPoint(IPAddress.Loopback, port);
                async Task Wait(Func<bool> ready)
                {
                    for (int i = 0; i < 150 && !ready(); i++) await Task.Delay(20);
                    check(ready(), source.Name + " UDP state transition");
                }
                await sender.SendAsync(new byte[5], target);
                await Wait(() => stream.Latest.State.Contains("格式"));
                foreach (int n in new[] { 1, 2, 2, 1, 3 }) await sender.SendAsync(Packet(source, n), target);
                await Wait(() => stream.Latest.Frame?.Ms == 300);
                var s = stream.Latest.Frame!.Sample;
                check(s is { SpeedMps: 20, Throttle: 1, Brake: > .49 and < .51, Steering: -1 }, "live SI conversion and steering sign");
                check(s.StagePositionM == (source == DrivingSource.Wrc ? 6d : null), "no fabricated track distance");
                if (source == DrivingSource.Horizon)
                {
                    await sender.SendAsync(new byte[324], target);
                    await Wait(() => stream.Latest.Frame == null);
                }
                else await Wait(() => stream.Latest.State.Contains("断流"));
            }
            using var again = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
            var drive = DriveImport.Read(files.Single(), source.Entry, "", null);
            check(!drive.Complete && drive.Stats is { Frames: 3, BrakeEvents: 1, AverageKmh: 72 }, "file saved once, duplicates excluded, port released");
        }

        var schema = Tree(w =>
        {
            Open(w, "1"); Open(w, "stats"); Open(w, "5"); Open(w, "bits"); Open(w, "1");
            Open(w, "display"); Open(w, "name"); w.Write((byte)1); Word(w, "schinese"); Word(w, "测试");
            for (int i = 0; i < 7; i++) w.Write((byte)8);
        });
        var cache = Tree(w =>
        {
            Open(w, "cache"); Open(w, "5"); w.Write((byte)2); Word(w, "data"); w.Write(2);
            w.Write((byte)8); w.Write((byte)8);
        });
        check(SteamAchievements.Parse("1", schema, cache).Single() is { Title: "测试", Earned: true }, "Steam achievement localized bit");
        check(SteamAchievements.Parse("1", schema, cache[..^1]).Single().Earned == null, "truncated cache is unknown");
        check(SteamAchievements.Parse("1", schema, null).Single().Earned == null, "missing account is unknown");
    }
    static void Word(BinaryWriter w, string value) => w.Write(System.Text.Encoding.UTF8.GetBytes(value + "\0"));
    static void Open(BinaryWriter w, string name) { w.Write((byte)0); Word(w, name); }
    static byte[] Tree(Action<BinaryWriter> put)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        put(w); w.Write((byte)8);
        return stream.ToArray();
    }
}
