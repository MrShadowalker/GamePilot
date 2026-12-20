namespace GamePilot.Core.Analytics;

// Stable protocol keys. No arbitrary event names, labels or properties.
public enum Feature { LibraryLaunch, GuideRead, HudSave, HudVisible, PluginEnable, CaptureReady, TrainingRead, BackupManual }
[Flags] public enum Failure { None=0, Source=1, Permission=2, Format=4, Timeout=8, Storage=16, Other=32 }
public sealed record UsageItem(string Key, bool Eligible, bool Attempted, bool Succeeded, Failure Failures);
public sealed record UsageDay(DateOnly Day, IReadOnlyList<UsageItem> Items);

// No implementation or registration in the local client. Network consent is separate.
public interface IUsageEndpoint
{
    Task SubmitAsync(int schema, Guid installation, Version version, UsageDay snapshot, long revision, CancellationToken cancellation);
}

public sealed class Usage
{
    public static string Key(Feature f) => f switch {
        Feature.LibraryLaunch=>"library.launch", Feature.GuideRead=>"guide.read", Feature.HudSave=>"hud.save",
        Feature.HudVisible=>"hud.visible", Feature.PluginEnable=>"plugin.enable", Feature.CaptureReady=>"capture.ready",
        Feature.TrainingRead=>"training.read", Feature.BackupManual=>"backup.manual",
        _=>throw new ArgumentOutOfRangeException(nameof(f))
    };
    readonly UsageStore store;
    readonly TimeProvider clock;
    readonly object gate=new();
    readonly Dictionary<(int Day,Feature Feature),int> pending=[];
    readonly Dictionary<(int Day,Feature Feature),int> seen=[];
    Task writer=Task.CompletedTask;
    bool writing;
    int currentDay=-1;
    const int EligibleBit=1, AttemptBits=3, SuccessBits=7;
    volatile bool failed;
    public bool Failed=>failed;
    public bool Enabled { get; private set; }
    public long Generation { get; private set; }
    public DateTimeOffset Since { get; private set; }
    int Today=>DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).DayNumber;

    public Usage(string root, TimeProvider? clock=null)
    {
        store=new(root);
        this.clock=clock??TimeProvider.System;
        try
        {
            if(store.Consented) Start();
            else store.Purge();
        }
        catch { failed=true; }
    }
    void Start()
    {
        lock(gate)
        {
            Since=clock.GetUtcNow();
            Enabled=true;
            writer=Task.Run(()=>{ try { store.Prune(Today); } catch { failed=true; } });
        }
    }

    // UI serializes consent actions. Invalidate outstanding async event tickets immediately.
    public async Task ResetAsync(bool enable)
    {
        Task previous;
        lock(gate)
        {
            Enabled=false;
            Generation++;
            seen.Clear();
            pending.Clear();
            previous=writer;
        }
        try
        {
            store.Revoke();
            await previous;
            await Task.Run(store.Purge);
            failed=false;
            if(enable)
            {
                store.Grant();
                Start();
            }
        }
        catch { failed=true; }
    }

    public void Eligible(Feature f)=>Add(f,EligibleBit);
    public void Attempt(Feature f)=>Add(f,AttemptBits);
    public void Success(Feature f)=>Add(f,SuccessBits);
    public void Fail(Feature f,Failure reason)
    {
        if(reason!=Failure.None && Enum.IsDefined(reason)) Add(f,AttemptBits|((int)reason<<3));
    }

    void Add(Feature f,int flags)
    {
        lock(gate)
        {
            if(!Enabled || failed || !Enum.IsDefined(f)) return;
            int day=Today;
            if(day!=currentDay) { currentDay=day; seen.Clear(); }
            var key=(day,f);
            int before=seen.GetValueOrDefault(key);
            if((before|flags)==before) return;
            bool active=seen.Values.Any(x=>(x&2)!=0);
            seen[key]=before|flags;
            // Eligibility alone is not activity, even if yesterday's writer is still active.
            if(!active)
            {
                if(flags==EligibleBit) return;
                foreach(var pair in seen) pending[pair.Key]=pair.Value;
            }
            else pending[key]=seen[key];
            if(writing) return;
            writing=true;
            writer=Task.Run(Write);
        }
    }
    void Write()
    {
        while(true)
        {
            Dictionary<(int,Feature),int> batch;
            lock(gate)
            {
                if(pending.Count==0) { writing=false; return; }
                batch=new(pending);
                pending.Clear();
            }
            try { store.Merge(batch,Today); }
            catch
            {
                lock(gate) { failed=true; seen.Clear(); pending.Clear(); writing=false; }
                return;
            }
        }
    }
    public async Task<UsageDay[]> ReadAsync()
    {
        Task barrier;
        long epoch;
        lock(gate)
        {
            if(!Enabled) return [];
            epoch=Generation;
            barrier=writer;
        }
        await barrier;
        try
        {
            var rows=await Task.Run(()=>store.Read(Today));
            return epoch==Generation && Enabled ? rows : [];
        }
        catch { failed=true; return []; }
    }
}

public sealed class VisibilityInterval
{
    nint last;
    long start,previous;
    public bool Sample(nint window,long milliseconds)
    {
        if(window==0 || window!=last || milliseconds-previous>1000 || milliseconds<previous)
            start=milliseconds;
        last=window;
        previous=milliseconds;
        return window!=0 && milliseconds-start>=30000;
    }
}
