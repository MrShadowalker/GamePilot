using GamePilot.Sdk;
namespace GamePilot.Core.Adapters;

public static class WrcPackets
{
    public const string GameId = "1849250";
    public const int Size = 237;
    public static bool Matches(string path) => DrivingSource.FileSource(path) == DrivingSource.Wrc;
    public static IEnumerable<(long Ms, DrivingSample Sample)> Read(Stream stream) => DrivingSource.Wrc.Read(stream);
}
