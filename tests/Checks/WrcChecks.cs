using GamePilot.Sdk;
using GamePilot.Core.Adapters;
using GamePilot.Core.Domains.Driving;

static class WrcChecks
{
    static byte[] Packet(ulong uid, float time, float brake, float steering, double length = 5000)
    {
        using var stream = new MemoryStream(new byte[237]);
        using var w = new BinaryWriter(stream);
        w.Write(uid);
        stream.Position = 41;
        w.Write(20f);
        w.Write(35f); // transmission speed must not override body speed
        stream.Position = 197;
        w.Write(.5f);
        w.Write(brake);
        stream.Position = 209;
        w.Write(steering);
        w.Write(0f);
        w.Write(time);
        w.Write(20d * time);
        w.Write(length);
        return stream.ToArray();
    }

    public static void Run(string dir, Action<bool, string> check)
    {
        var first = Packet(1, 0, .5f, -1);
        var second = Packet(2, .2f, 0, 1);
        var path = Path.Combine(dir, "stage.wrcbin");
        File.WriteAllBytes(path, [.. first, .. second, .. Packet(3, .4f, 0, 1)]);
        var game = new Game(WrcPackets.GameId, "WRC", "", 0, 0);
        var run = DriveImport.Read(path, game, "A", null);
        using var csv = new StringReader("time_ms,speed_mps,throttle,brake,steering,position_m\n0,20,.5,.5,-1,0\n200,20,.5,0,1,4\n400,20,.5,0,1,8");
        check(run.Stats == DrivingEngine.Analyze(RallyCsv.Read(csv, true)), "WRC and standard CSV metrics agree");
        check(!run.Complete && run.Stats.BrakeEvents == 1 && run.Stats.TopKmh == 72, "WRC capture is not a confirmed finish");
        using var input = File.OpenRead(path);
        var rows = WrcPackets.Read(input).ToList();
        check(rows[0].Sample.Steering == -1 && rows[1].Sample is { Steering: 1, StagePositionM: > 3.99 and < 4.01 }, "WRC left, right and metres");
        void Reject(byte[] bytes, string name, string id = WrcPackets.GameId)
        {
            var bad = Path.Combine(dir, "bad.wrcbin");
            File.WriteAllBytes(bad, bytes);
            try { DriveImport.Read(bad, game with { Id = id }, "A", null); }
            catch (InvalidDataException) { check(true, name); return; }
            check(false, name);
        }
        Reject([.. first, .. second, 1], "WRC partial frame");
        Reject([.. first, .. second], "WRC cannot be labelled as DR2", RallyBridge.GameId);
        Reject([.. first, .. second, .. second], "WRC duplicated uid");
        Reject([.. first, .. second, .. Packet(3, 0, 0, 0)], "WRC stage reset");
        Reject([.. first, .. Packet(2, .2f, 0, 0, 42)], "WRC different route");
        Reject([.. first, .. Packet(2, .2f, float.NaN, 0)], "WRC invalid pedal");
    }
}
