using GamePilot.Sdk;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
namespace GamePilot.Core;

public sealed class Sessions : IDisposable
{
    public event Action<Plugin,bool>? FirstResponse;
    sealed class Job : IDisposable
    {
        readonly CancellationTokenSource stop = new();
        readonly SessionBus bus;
        readonly Guid lease;
        readonly Manifest info;
        public volatile Result? Latest;
        public volatile bool Waiting;
        public Task Completion { get; }
        readonly Players.PlayerAccess access;
        readonly Action<Plugin,bool>? firstResponse;
        public Job(Plugin p, Game g, SessionBus stream,Players.PlayerAccess access,Action<Plugin,bool>? firstResponse)
        {
            this.access=access;
            this.firstResponse=firstResponse;
            info = p.Info;
            bus = stream;
            lease = bus.Attach(info.Id);
            var ct = stop.Token;
            Completion = Task.Run(() => Read(p, g, ct));
        }

        async Task Read(Plugin p, Game g, CancellationToken ct)
        {
            bool first=true;
            using var proc = new Process
            {
                StartInfo = new(p.Binary)
                {
                    WorkingDirectory = Path.GetDirectoryName(p.Binary)!,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    StandardInputEncoding = new UTF8Encoding(false),
                    StandardOutputEncoding = Encoding.UTF8
                }
            };
            void Terminate() { try { proc.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }
            try
            {
                ct.ThrowIfCancellationRequested();
                PluginPackage.BeforeLaunch(p);
                Plugins.FilterEnvironment(proc.StartInfo);
                proc.Start();
                using var forced = new CancellationTokenSource();
                using var killer = forced.Token.Register(Terminate);
                using var reg = ct.Register(() => forced.CancelAfter(400));
                await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new Query(info.Api, [g with { Folder = "" }])).AsMemory(), ct);
                var lines = new BoundedLines(proc.StandardOutput);
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var batch = info.Api == 2 ? bus.Read(info) : null;
                    if (info.Api == 2 && batch == null)
                    {
                        if (proc.HasExited) throw new EndOfStreamException();
                        Waiting = true; Latest = null;
                        bus.Publish(info, lease, []);
                        await Task.Delay(200, ct);
                        continue;
                    }
                    using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        deadline.CancelAfter(5000);
                        using var expired = deadline.Token.Register(() => { if (!ct.IsCancellationRequested) Terminate(); });
                        Result? result;
                        Signal[] outputs = [];
                        if (info.Api == 2)
                        {
                            await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(batch! with{Player=access.Read(info)}).AsMemory(), deadline.Token);
                            var reply = JsonSerializer.Deserialize<Reply>(await lines.Next(deadline.Token)) ?? throw new InvalidDataException();
                            result = reply.Display; outputs = reply.Outputs;
                        }
                        else result = JsonSerializer.Deserialize<Result>(await lines.Next(deadline.Token));
                        if (result?.Api != info.Api || string.IsNullOrWhiteSpace(result.Summary) ||
                            result.Metrics is not { Length: > 0 and <= 6 } ||
                            result.Metrics.Any(m => m?.Label == null || m.Value == null || m.Label.Length > 24 || m.Value.Length > 48))
                            throw new InvalidDataException();
                        if (info.Api == 2) bus.Publish(info, lease, outputs);
                        Latest = result; Waiting = false;
                        if(first){first=false;if(!ct.IsCancellationRequested)firstResponse?.Invoke(p,true);}
                    }
                    if (info.Api == 2) await Task.Delay(1000, ct);
                }
            }
            catch (Exception) { Latest = null; if(first && !ct.IsCancellationRequested)firstResponse?.Invoke(p,false); }
            finally
            {
                bus.Detach(info.Id, lease);
                try { proc.StandardInput.Close(); await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromMilliseconds(400)); }
                catch { Terminate(); }
            }
        }
        public void Dispose()
        {
            bus.Detach(info.Id, lease);
            stop.Cancel();
            stop.Dispose();
        }
    }

    sealed class BoundedLines(StreamReader reader)
    {
        readonly char[] buffer = new char[4096];
        int pos, end;
        public async Task<string> Next(CancellationToken ct)
        {
            var line = new StringBuilder();
            while (true)
            {
                if (pos == end)
                {
                    pos = 0;
                    end = await reader.ReadAsync(buffer.AsMemory(), ct);
                    if (end == 0) throw new EndOfStreamException();
                }
                var ch = buffer[pos++];
                if (ch == '\n') return line.ToString();
                if (line.Length >= 65536) throw new InvalidDataException();
                line.Append(ch);
            }
        }
    }

    public Players.PlayerAccess Players {get;}=new();
    readonly Dictionary<(string game, string plugin), Job> jobs = [];
    readonly Dictionary<string, SessionBus> buses = [];
    readonly Dictionary<(string, string), string> blocked = [];
    readonly Dictionary<string, (Manifest Source, Guid Lease)> feeds = [];
    public Guid? Subscription(string game) => feeds.TryGetValue(game, out var f) ? f.Lease : null;
    public void Deliver(string game, Guid lease, params Signal[] data)
    {
        if (feeds.TryGetValue(game, out var f) && lease == f.Lease) buses[game].Publish(f.Source, lease, data);
    }
    public int Count => jobs.Count;
    public Result? Data(string game, string plugin) => jobs.GetValueOrDefault((game, plugin))?.Latest;
    public string State(string game, string plugin)
    {
        if (blocked.TryGetValue((game, plugin), out var reason)) return reason;
        if (!jobs.TryGetValue((game, plugin), out var job)) return "待机";
        if (job.Completion.IsCompleted) return "启动失败，重新启用可重试";
        if (job.Waiting) return "等待数据";
        return job.Latest == null ? "连接中" : "运行中";
    }
    public void Sync(IEnumerable<Game> games, IEnumerable<Plugin> enabled, Preferences prefs, Manifest? feed = null)
    {
        var active = games.Where(g => prefs.Detect && g.Running).ToList();
        var plugins = enabled.Where(p => !prefs.Disabled.Contains(p.Info.Id)).ToList();
        var wanted = new Dictionary<(string game, string plugin), (Game game, Plugin plugin)>();
        var subscribed = new HashSet<string>();
        blocked.Clear();
        foreach (var g in active)
        {
            if (!buses.ContainsKey(g.Id)) buses.Add(g.Id, new(g.Id));
            var plan = CapabilityPlan.Resolve(g.Id, plugins, prefs.For(g.Id), feed);
            if (feed?.GameIds?.Contains(g.Id) == true && CapabilityPlan.Valid(feed) && plan.Ordered.Any(p => (p.Info.Requires ?? []).Concat(p.Info.Optional ?? []).Intersect(feed.Provides ?? []).Any()))
            {
                subscribed.Add(g.Id);
                if (!feeds.ContainsKey(g.Id)) feeds.Add(g.Id, (feed, buses[g.Id].Attach(feed.Id)));
            }
            foreach (var (id, reason) in plan.Blocked) blocked[(g.Id, id)] = reason;
            foreach (var p in plan.Ordered) wanted[(g.Id, p.Info.Id)] = (g, p);
        }
        foreach (var key in jobs.Keys.Except(wanted.Keys).ToArray()) { jobs[key].Dispose(); jobs.Remove(key); }
        foreach (var id in feeds.Keys.Except(subscribed).ToArray()) { var old = feeds[id]; buses[id].Detach(old.Source.Id, old.Lease); feeds.Remove(id); }
        foreach (var id in buses.Keys.Except(active.Select(g => g.Id)).ToArray()) buses.Remove(id);
        foreach (var (key, pair) in wanted)
            if (!jobs.ContainsKey(key)) jobs.Add(key, new Job(pair.plugin, pair.game, buses[key.game],Players,FirstResponse));
    }
    public void Dispose()
    {
        var pending = jobs.Values.Select(x => x.Completion).ToArray();
        foreach (var j in jobs.Values) j.Dispose();
        Players.Clear();
        jobs.Clear(); feeds.Clear(); buses.Clear(); blocked.Clear();
        Task.WaitAll(pending, 900);
    }
}
