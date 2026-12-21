using GamePilot.Core;

// Tests operate on isolated build output. Only the desktop uses the embedded trusted index.
internal static class PluginFixtures
{
    public static Plugin Load(string dir)
    {
        var pkg=new PluginPackage(dir);
        return pkg.Verify(new Dictionary<string,string>{{pkg.Info.Id,pkg.Digest}});
    }

    public static List<Plugin> Discover(string root)
    {
        var pins=new Dictionary<string,string>();
        foreach(var id in PluginPolicy.Bundled)
        {
            var folder=Path.Combine(root,id);
            if(Directory.Exists(folder))pins[id]=new PluginPackage(folder).Digest;
        }
        return Plugins.Discover(root,pins);
    }
}
