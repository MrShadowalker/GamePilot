namespace GamePilot.Sdk;

public sealed record PlayerOption(string Key,string Title,string[] Choices);

// Sent only to the selected plugin. Alias has meaning only within that plugin.
public sealed record PlayerContext(Guid Alias,IReadOnlyDictionary<string,string> Preferences)
{
    public string? Get(string key)=>Preferences.GetValueOrDefault(key);
}

public sealed record PluginPreferences(long Revision,Guid Alias,Dictionary<string,string> Values)
{
    public static bool ValidPlugin(string? id)=>id is {Length:>0 and <=48} &&
        char.IsAsciiLetter(id[0]) && id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_');
    public static bool Key(string? value)=>value is {Length:>0 and <=32} &&
        char.IsAsciiLetter(value[0]) && value.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_');
    public static bool Choice(string? value)=>value is {Length:>0 and <=32} &&
        value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-' or '.');
    public bool Valid()=>Revision is >=0 and <long.MaxValue && Values is {Count:<=16} &&
        Values.All(pair=>Key(pair.Key)&&Choice(pair.Value));
}
