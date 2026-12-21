using System.Collections.Concurrent;
using GamePilot.Sdk;

namespace GamePilot.Core.Players;

// Per-login grants. Session workers read snapshots without consulting the network or the desktop UI.
public sealed class PlayerAccess
{
    readonly ConcurrentDictionary<string,(Manifest Owner,PlayerContext View,long Until)> grants=new();
    public static bool Valid(Manifest m)
    {
        var options=m.PlayerOptions;
        if(options==null)return true;
        return PluginPreferences.ValidPlugin(m.Id) && !(m.Scope=="session" && m.Api==1) &&
            options.Length<=16 && options.All(o=>o!=null && PluginPreferences.Key(o.Key) &&
                o.Title is {Length:>0 and <=40} && !o.Title.Any(char.IsControl) &&
                o.Choices is {Length:>0 and <=16} && o.Choices.All(PluginPreferences.Choice) &&
                o.Choices.Distinct().Count()==o.Choices.Length) && options.Select(o=>o.Key).Distinct().Count()==options.Length;
    }

    public void Enable(Manifest manifest,PluginPreferences doc)=>
        grants[manifest.Id]=(manifest,Project(manifest,doc),Environment.TickCount64+1_800_000);

    public void Refresh(Manifest manifest,PluginPreferences doc)
    {
        if(grants.TryGetValue(manifest.Id,out var old) && ReferenceEquals(old.Owner,manifest)
            && old.Until>Environment.TickCount64 && old.View.Alias==doc.Alias)
            grants.TryUpdate(manifest.Id,(manifest,Project(manifest,doc),old.Until),old);
    }

    static PlayerContext Project(Manifest manifest,PluginPreferences doc)
    {
        if(!Valid(manifest)||manifest.PlayerOptions==null||!doc.Valid()||doc.Revision<=0||doc.Alias==Guid.Empty)
            throw new InvalidDataException();
        var settings=new Dictionary<string,string>();
        foreach(var option in manifest.PlayerOptions)
            if(doc.Values.TryGetValue(option.Key,out var value)&&option.Choices.Contains(value))settings[option.Key]=value;
        return new(doc.Alias,settings.AsReadOnly());
    }

    public PlayerContext? Read(Manifest m)=>grants.TryGetValue(m.Id,out var grant) &&
        ReferenceEquals(grant.Owner,m) && Environment.TickCount64<grant.Until ? grant.View:null;
    public void Revoke(string id)=>grants.TryRemove(id,out _);
    public void Clear()=>grants.Clear();
}
