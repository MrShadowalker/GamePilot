namespace GamePilot.Sdk;

public record Game(string Id, string Name, string Folder, long Bytes, long LastPlayed, bool Running = false, bool Local = false);
public record Query(int Api, Game[] Games, string? Report = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PlayerContext? Player {get;init;}
}
public record Metric(string Label, string Value, double? Fraction = null);
public record Result(int Api, string Summary, Metric[] Metrics);
public sealed record PluginDependency(string Id,string MinVersion,string MaxVersionExclusive,string PublisherKey);
public record Manifest(string Id, string Name, string Description, int Api, string Scope, string[]? GameIds = null,
    string[]? Domains = null, string[]? Provides = null, string[]? Requires = null, string[]? Optional = null)
{
    public string? PluginVersion {get;init;}
    public string? Publisher {get;init;}
    public string? ReleaseNotes {get;init;}
    public Guid? PublisherCode {get;init;}
    public string? PublisherBio {get;init;}
    public string? ReleaseDate {get;init;}
    public string? MinHost {get;init;}
    public string? MaxHostExclusive {get;init;}
    public PluginDependency[]? Dependencies {get;init;}
    public string[]? Permissions {get;init;}
    public PlayerOption[]? PlayerOptions {get;init;}
}

public static class Worker
{
    public static int Run(Func<Query, Result> execute)
    {
        Console.InputEncoding = System.Text.Encoding.UTF8;
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        try
        {
            var request = System.Text.Json.JsonSerializer.Deserialize<Query>(Console.ReadLine() ?? "");
            if (request?.Api != 1) return 2;
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(execute(request)));
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e.GetType().Name); return 1; }
    }
}
