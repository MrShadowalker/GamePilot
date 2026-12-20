namespace GamePilot.Core.Analytics;

// Stable protocol keys. No arbitrary event names, labels or properties.
public enum Feature { LibraryLaunch, GuideRead, HudSave, HudVisible, PluginEnable, CaptureReady, TrainingRead, BackupManual }
[Flags] public enum Failure { None=0, Source=1, Permission=2, Format=4, Timeout=8, Storage=16, Other=32 }
public sealed record UsageItem(string Key, bool Eligible, bool Attempted, bool Succeeded, Failure Failures);
public sealed record UsageDay(DateOnly Day, IReadOnlyList<UsageItem> Items);

public sealed record UsageUpload(int Schema, Guid Installation, string Version, UsageDay Snapshot, long Revision);

public static class UsageKeys
{
    public static string Key(Feature f) => f switch {
        Feature.LibraryLaunch=>"library.launch", Feature.GuideRead=>"guide.read", Feature.HudSave=>"hud.save",
        Feature.HudVisible=>"hud.visible", Feature.PluginEnable=>"plugin.enable", Feature.CaptureReady=>"capture.ready",
        Feature.TrainingRead=>"training.read", Feature.BackupManual=>"backup.manual",
        _=>throw new ArgumentOutOfRangeException(nameof(f))
    };
    public static readonly IReadOnlyList<string> All=Array.AsReadOnly(Enum.GetValues<Feature>().Select(Key).ToArray());
}
