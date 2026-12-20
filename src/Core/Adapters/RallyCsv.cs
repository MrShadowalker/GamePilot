using System.Globalization;
using GamePilot.Sdk;
namespace GamePilot.Core.Adapters;

// Reads the numeric, unquoted samples.csv exported by the standalone recorder.
public static class RallyCsv
{
    public static IEnumerable<(long Ms, DrivingSample Sample)> Read(TextReader reader)
    {
        var header = (reader.ReadLine() ?? "").Split(',');
        int Index(string key) => Array.IndexOf(header, key);
        int time = Index("t"), speed = Index("kmh"), gas = Index("gas"), brake = Index("brake"), steer = Index("steer"), distance = Index("d");
        if (time < 0 || speed < 0 && brake < 0 || header.Distinct().Count() != header.Length)
            throw new InvalidDataException("需要 t 和 kmh 或 brake 列，且列名不能重复。");
        long previous = -1;
        int row = 1;
        while (reader.ReadLine() is string line)
        {
            row++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            var fields = line.Split(',');
            if (fields.Length != header.Length) throw new InvalidDataException($"第 {row} 行列数不匹配");
            double? Number(int i)
            {
                if (i < 0 || string.IsNullOrWhiteSpace(fields[i])) return null;
                if (!double.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
                    throw new InvalidDataException($"第 {row} 行 {header[i]} 无效");
                return value;
            }
            var seconds = Number(time);
            if (seconds is null or < 0 or > 9000000000000000) throw new InvalidDataException($"第 {row} 行时间无效");
            var ms = (long)Math.Round(seconds.Value * 1000);
            var sample = new DrivingSample(Number(speed) / 3.6, Number(gas), Number(brake), Number(steer), Number(distance));
            if (!sample.Valid || ms < previous) throw new InvalidDataException($"第 {row} 行数据越界或时间倒退");
            previous = ms;
            yield return (ms, sample);
        }
    }
}
