using System.Net;
using System.Net.Http.Json;
using GamePilot.Sdk;

namespace GamePilot;

internal sealed partial class DesktopAccount
{
    static string PreferencePath(string plugin)=>PluginPreferences.ValidPlugin(plugin)
        ? $"api/me/plugins/{plugin}/preferences" : throw new ArgumentException();

    public async Task<PluginPreferences> PullOptions(string plugin)=>
        await client.GetFromJsonAsync<PluginPreferences>(PreferencePath(plugin))??throw new InvalidDataException();

    public async Task<PluginPreferences?> PushOptions(string plugin,PluginPreferences draft)
    {
        using var response=await client.PostAsJsonAsync(PreferencePath(plugin),draft);
        if(response.StatusCode==HttpStatusCode.Conflict)return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PluginPreferences>()??throw new InvalidDataException();
    }
}
