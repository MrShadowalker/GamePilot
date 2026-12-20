using GamePilot.Core;
using GamePilot.Core.Analytics;

static class UsageChecks
{
    sealed class Clock:TimeProvider
    {
        public DateTimeOffset Now=new(2026,1,1,23,59,59,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    public static async Task Run(string temp,Action<bool,string> check)
    {
        var clock=new Clock();
        string root=Path.Combine(temp,"usage");
        var sdk=new Usage(root,clock);
        sdk.Success(Feature.GuideRead);
        check(!sdk.Enabled && !Directory.Exists(root) && (await sdk.ReadAsync()).Length==0,"Usage off by default, no files");
        await sdk.ResetAsync(true);
        sdk.Eligible(Feature.HudSave);
        check(sdk.Enabled && !sdk.Failed && (await sdk.ReadAsync()).Length==0,"Eligibility and idle startup do not generate a day");
        sdk.Fail(Feature.LibraryLaunch,Failure.Timeout);
        Parallel.For(0,1000,_=>sdk.Success(Feature.LibraryLaunch));
        sdk.Success((Feature)888);
        var day=(await sdk.ReadAsync()).Single();
        var launch=day.Items.Single(x=>x.Key=="library.launch");
        check(day.Items.Count==2 && launch is { Eligible:true,Attempted:true,Succeeded:true,Failures:Failure.Timeout }
            && !day.Items.Single(x=>x.Key=="hud.save").Attempted,"Daily deduplication, whitelist and success after failure");
        var reopened=new Usage(root,clock);
        reopened.Attempt(Feature.LibraryLaunch);
        check((await reopened.ReadAsync()).Single().Items.Single(x=>x.Key=="library.launch").Succeeded,"Opt-in persists and merge never downgrades success");
        clock.Now=clock.Now.AddSeconds(1);
        foreach(var f in Enum.GetValues<Feature>()) reopened.Success(f);
        var days=await reopened.ReadAsync();
        check(days.Length==2 && days[0].Items.Count==8 && days[0].Day.Day==2,"UTC rollover and eight stable keys");
        clock.Now=clock.Now.AddDays(29);
        check((await reopened.ReadAsync()).Single().Day.Day==2,"Keep only 30 UTC dates");
        var backup=new LocalStore(root).Backup();
        var restored=Path.Combine(temp,"other-install");
        var local=new LocalStore(restored);
        local.Restore(backup);
        check(!new Usage(restored).Enabled && !File.Exists(Path.Combine(restored,"usage.sqlite")),"Settings restore cannot opt in another installation");
        long generation=reopened.Generation;
        reopened.Success(Feature.TrainingRead);
        await reopened.ResetAsync(true);
        check(reopened.Enabled && reopened.Generation!=generation && (await reopened.ReadAsync()).Length==0,"Clear while writing, remain opted in");
        reopened.Success(Feature.HudVisible);
        await reopened.ResetAsync(false);
        reopened.Success(Feature.CaptureReady);
        check(!new Usage(root).Enabled && !Directory.GetFiles(root,"usage*").Any(),"Revocation drains in-flight writes and removes usage data");
        var blocked=Path.Combine(temp,"blocked");
        File.WriteAllText(blocked,"");
        var broken=new Usage(blocked);
        await broken.ResetAsync(true);
        check(broken.Failed && !broken.Enabled,"Storage faults do not activate analytics");
        var interval=new VisibilityInterval();
        bool early=false;
        for(int i=0;i<30000;i+=250) early|=interval.Sample(1,i);
        check(!early && interval.Sample(1,30000) && !interval.Sample(2,30250),"HUD requires 30 seconds in one window");
        interval.Sample(0,30500);
        check(!interval.Sample(2,30750) && !interval.Sample(2,70000),"Hidden HUD and stalled frames reset the interval");
    }
}
