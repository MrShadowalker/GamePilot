using System.Text.Json;

namespace GamePilot.Core;

public sealed record GuideBook(string Game, string Advice, string[] Sources, IReadOnlyDictionary<string, string> Tips)
{
    const string Prefix = "GamePilot.Guides.";
    public static IEnumerable<string> AppIds => typeof(GuideBook).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
        .Select(n => n[Prefix.Length..^5]);

    public static GuideBook? Load(string app)
    {
        if (!uint.TryParse(app, out _)) return null;
        using var stream = typeof(GuideBook).Assembly.GetManifestResourceStream(Prefix + app + ".json");
        return stream == null ? null : JsonSerializer.Deserialize<GuideBook>(stream);
    }
}
