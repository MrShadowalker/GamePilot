using GamePilot.Core.Activity;
using GamePilot.Core.Domains.Driving;
using GamePilot.Sdk;
using System.Security.Cryptography;
namespace GamePilot.Core.Adapters;

public static class DriveImport
{
    public static Drive Read(string file, Game game, string route, string? context)
    {
        using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var initialStamp = File.GetLastWriteTimeUtc(file);
        var initialLength = input.Length;
        if (input.Length > 64 * 1024 * 1024) throw new InvalidDataException("文件超过 64 MiB。");
        var hash = Convert.ToHexString(SHA256.HashData(input));
        input.Position = 0;
        var native = DrivingSource.FileSource(file);
        if (native != null && native.Id != game.Id) throw new InvalidDataException("遥测文件与所选游戏不匹配。");
        var stats = DrivingEngine.Analyze(native != null ? native.Read(input) : ReadCsv(input, game));
        if (input.Length != initialLength || File.GetLastWriteTimeUtc(file) != initialStamp)
            throw new IOException("文件正在变化，请在记录结束后导入。");
        return new($"import/{game.Id}/{hash}", game.Id, game.Name, route.Trim().Length == 0 ? "未知赛段" : route.Trim(),
            context?.Trim(), new DateTimeOffset(initialStamp).ToUnixTimeMilliseconds(), hash, null, null, native == null, stats);
    }

    static IEnumerable<(long Ms, GamePilot.Sdk.DrivingSample Sample)> ReadCsv(Stream input, Game game)
    {
        using var reader = new StreamReader(input, leaveOpen: true);
        var header = reader.ReadLine()?.Split(',') ?? [];
        bool standard = header.Contains("time_ms");
        if (!standard && game.Id != RallyBridge.GameId) throw new InvalidDataException("跨游戏导入需要标准 CSV 的 time_ms 列。");
        reader.DiscardBufferedData();
        input.Position = 0;
        foreach (var row in RallyCsv.Read(reader, standard)) yield return row;
    }
}
