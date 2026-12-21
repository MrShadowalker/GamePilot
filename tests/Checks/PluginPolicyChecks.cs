using System.Security.Cryptography;
using System.Text.Json;
using GamePilot.Core;
using GamePilot.Sdk;

internal static class PluginPolicyChecks
{
    public static void Run(string temp,Action<bool,string> check)
    {
        static bool Rejected(Action action)
        {
            try{action();return false;}
            catch(InvalidDataException){return true;}
        }
        var manifest=new Manifest("Sample","Sample","Test",1,"library"){
            Publisher="Example",PluginVersion="1.0.0",MinHost="0.7.5",MaxHostExclusive="1.0.0",
            Permissions=["library.read"]
        };
        var min=new Version(0,7,5);
        PluginPolicy.Validate(manifest,min);
        check(Rejected(()=>PluginPolicy.Validate(manifest,new(0,7,4))) &&
            Rejected(()=>PluginPolicy.Validate(manifest,new(1,0,0))),"plugin host bounds inclusive/exclusive");
        check(Rejected(()=>PluginPolicy.Validate(manifest with{PluginVersion="1.1"},min)) &&
            Rejected(()=>PluginPolicy.Validate(manifest with{Api=3},min)),"malformed version and unknown API refused");
        check(Rejected(()=>PluginPolicy.Validate(manifest with{Permissions=[]},min)) &&
            Rejected(()=>PluginPolicy.Validate(manifest with{Permissions=["library.read","session.read"]},min)),
            "missing and excessive permissions rejected");
        var root=Path.Combine(temp,"plugins");
        var dir=Directory.CreateDirectory(Path.Combine(root,manifest.Id)).FullName;
        File.WriteAllText(Path.Combine(dir,"plugin.json"),JsonSerializer.Serialize(manifest));
        File.WriteAllText(Path.Combine(dir,"GamePilot.Sample.exe"),"synthetic fixture, never executed");
        var dependency=Path.Combine(dir,"asset.txt");
        File.WriteAllText(dependency,"first");
        var errors=new List<string>();
        check(Plugins.Discover(root,null,errors.Add).Count==0 && errors.Count==1,"unsigned plugin blocked with reason");
        using var first=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var second=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        new PluginPackage(dir).Sign(first);
        var initial=Plugins.Discover(root).Single();
        var prefs=new Preferences{Trusted=["Sample"]};
        check(!initial.Approved(prefs),"old ID trust does not grant execution");
        prefs.Trusted.Add(initial.Proof!.Approval(initial.Info.Id));
        PluginPackage.BeforeLaunch(initial);
        check(initial.Approved(prefs),"exact package approved");
        File.WriteAllText(dependency,"second");
        check(Rejected(()=>PluginPackage.BeforeLaunch(initial)) && Plugins.Discover(root).Count==0,
            "changed dependency caught before launch");
        new PluginPackage(dir).Sign(first);
        var update=Plugins.Discover(root).Single();
        check(!update.Approved(prefs) && update.PreferenceId==initial.PreferenceId,
            "updated package requires consent while preserving same publisher namespace");
        new PluginPackage(dir).Sign(second);
        var replacement=Plugins.Discover(root).Single();
        check(!replacement.Approved(prefs) && replacement.PreferenceId!=initial.PreferenceId &&
            Rejected(()=>PluginPackage.BeforeLaunch(update)),"replacement publisher cannot inherit authorization or profile");
        File.WriteAllText(Path.Combine(dir,"plugin.sig"),"invalid");
        check(Plugins.Discover(root).Count==0,"malformed envelope isolated");
    }
}
