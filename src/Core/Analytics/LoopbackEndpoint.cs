using System.Net.Http.Json;
namespace GamePilot.Core.Analytics;

// Local development only. No endpoint override, system proxy, redirects or ambient credentials.
public sealed class LoopbackEndpoint(bool demo=false) : IUsageEndpoint
{
    static readonly HttpClient Client=new(new HttpClientHandler {
        UseProxy=false,AllowAutoRedirect=false,UseCookies=false
    }) { BaseAddress=new Uri("http://127.0.0.1:5187/"),Timeout=TimeSpan.FromSeconds(4) };

    public async Task SubmitAsync(int schema,Guid installation,Version version,UsageDay snapshot,long revision,CancellationToken cancellation)
    {
        using var request=new HttpRequestMessage(HttpMethod.Post,demo?"api/v1/demo/days":"api/v1/lab/days");
        request.Headers.Add("X-GamePilot-Local","1");
        var key=Environment.GetEnvironmentVariable("GP_INGEST_KEY");
        if(key is not { Length:64 } || !key.All(char.IsAsciiHexDigit)) throw new InvalidOperationException("Missing local ingest key");
        request.Headers.Authorization=new("Bearer",key);
        request.Content=JsonContent.Create(new UsageUpload(schema,installation,version.ToString(),snapshot,revision));
        using var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancellation);
        response.EnsureSuccessStatusCode();
    }
}

// A lab session sees only new signals, never pre-existing SQLite records.
public sealed class LabSession : IDisposable
{
    readonly Guid session=Guid.NewGuid();
    readonly Dictionary<DateOnly,Dictionary<Feature,int>> pending=[];
    readonly CancellationTokenSource stop=new();
    readonly object gate=new();
    long revision;
    bool sending,disposed;
    internal void Observe(DateOnly day,Feature feature,int flags)
    {
        lock(gate)
        {
            if(disposed) return;
            if(pending.Count>=7 && !pending.ContainsKey(day))
                foreach(var old in pending.Keys.Where(d=>d<day.AddDays(-6)).ToArray()) pending.Remove(old);
            if(!pending.TryGetValue(day,out var entries)) pending[day]=entries=[];
            var before=entries.GetValueOrDefault(feature);
            if((before|flags)==before) return;
            entries[feature]=before|flags;
            revision++;
        }
    }
    long accepted;
    public async Task<int> SendAsync(IUsageEndpoint endpoint,Version version,DateOnly today)
    {
        long ticket;
        CancellationToken cancellation;
        UsageDay[] batch;
        lock(gate)
        {
            if(disposed || sending || revision==accepted) return 0;
            foreach(var day in pending.Keys.Where(d=>d<today.AddDays(-6)).ToArray()) pending.Remove(day);
            ticket=revision;
            cancellation=stop.Token;
            batch=pending.Where(x=>x.Key<=today && x.Value.Values.Any(f=>(f&2)!=0)).Select(x=>
                new UsageDay(x.Key,x.Value.Select(p=>new UsageItem(Usage.Key(p.Key),true,(p.Value&2)!=0,
                    (p.Value&4)!=0,(Failure)(p.Value>>3))).ToArray())).ToArray();
            sending=true;
        }
        try
        {
            foreach(var day in batch)
                await endpoint.SubmitAsync(1,session,version,day,ticket,cancellation);
            lock(gate) accepted=ticket;
            return batch.Length;
        }
        finally { lock(gate) sending=false; }
    }
    public void Dispose()
    {
        lock(gate)
        {
            if(disposed) return;
            disposed=true;
            pending.Clear();
        }
        stop.Cancel();
        stop.Dispose();
    }
}
