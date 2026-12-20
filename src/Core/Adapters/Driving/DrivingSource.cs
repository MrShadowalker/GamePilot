using System.Buffers.Binary;
using GamePilot.Sdk;

namespace GamePilot.Core.Adapters;

public record DrivingSource(string Id, string Name, int Port, string Extension, int Size)
{
    public static readonly DrivingSource Wrc = new(WrcPackets.GameId, "EA SPORTS WRC", 20778, ".wrcbin", WrcPackets.Size);
    public static readonly DrivingSource Horizon = new("1551360", "Forza Horizon 5", 20779, ".fh5bin", 324);
    public static DrivingSource? For(Game game) => game.Id switch
    {
        WrcPackets.GameId => Wrc,
        "1551360" => Horizon,
        _ when game.Local => Path.GetFileName(game.Folder).ToLowerInvariant() switch
        {
            "forzahorizon5.exe" => Horizon,
            "wrc.exe" => Wrc,
            _ => null
        },
        _ => null
    };
    public static bool Supports(Game game) => Detect.Rally(game) || For(game) != null;
    public static DrivingSource? FileSource(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".wrcbin" => Wrc, ".fh5bin" => Horizon, _ => null
    };
    public Game Entry => new(Id, Name, "", 0, 0);

    public Packet? Decode(byte[] bytes)
    {
        if (bytes.Length != Size) throw new InvalidDataException("遥测数据包长度不匹配。");
        float F(int n) => BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(n));
        double D(int n) => BinaryPrimitives.ReadDoubleLittleEndian(bytes.AsSpan(n));
        Packet p;
        if (Id == WrcPackets.GameId)
        {
            var seconds = F(217);
            var length = D(229);
            if (!double.IsFinite(length) || length <= 0 || !float.IsFinite(seconds) || seconds < 0 || seconds > 86400)
                throw new InvalidDataException("WRC 计时或赛段长度无效。");
            p = new(BinaryPrimitives.ReadUInt64LittleEndian(bytes), (long)Math.Round(seconds * 1000d), length,
                new(F(41), F(197), F(201), F(209), D(221)));
        }
        else
        {
            var active = BinaryPrimitives.ReadInt32LittleEndian(bytes);
            if (active == 0) return null;
            if (active != 1) throw new InvalidDataException("FH5 驾驶状态无效。");
            var ms = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4));
            var steer = unchecked((sbyte)bytes[320]);
            p = new(ms, ms, 0, new(F(256), bytes[315] / 255d, bytes[316] / 255d, Math.Max(-1, steer / 127d), null));
        }
        if (!p.Sample.Valid || p.Sample.SpeedMps > 500) throw new InvalidDataException("驾驶通道越界。");
        return p;
    }

    public IEnumerable<(long Ms, DrivingSample Sample)> Read(Stream stream)
    {
        var buffer = new byte[Size];
        Packet? last = null;
        while (true)
        {
            var read = stream.ReadAtLeast(buffer, Size, throwOnEndOfStream: false);
            if (read == 0) yield break;
            if (read != Size) throw new InvalidDataException("遥测文件末包不完整。");
            if (Decode(buffer) is not { } p) continue;
            if (last != null && (p.Sequence <= last.Sequence || p.Ms < last.Ms || p.Length != last.Length))
                throw new InvalidDataException("遥测包乱序或包含多个赛段。");
            last = p;
            yield return (p.Ms, p.Sample);
        }
    }
}

public record Packet(ulong Sequence, long Ms, double Length, DrivingSample Sample);
