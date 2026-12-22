using System.Text.Json;

namespace GamePilot.Core;

// Immutable directories and one atomic pointer file for the entire selected batch.
public sealed class PluginStore
{
    sealed record Slot(Guid Folder,string Digest,string Publisher);
    sealed record Entry(Slot Current,Slot? Previous,Guid Batch,bool Pending);
    sealed record State(Guid Generation,Dictionary<string,Entry> Entries);
    readonly string root;
    readonly string index;
    readonly string versions;
    State state;
    readonly Dictionary<string,Plugin> loaded=new();
    public IReadOnlyCollection<Plugin> Installed=>loaded.Values;
    public string Scratch=>Path.Combine(root,"staging");
    public bool Managed(string id)=>loaded.ContainsKey(id);
    public Func<IEnumerable<Plugin>> HistoryReader()
    {
        var slots=state.Entries.Where(e=>e.Value.Previous!=null).ToArray();
        return ()=>slots.Select(e=>Open(e.Key,e.Value.Previous!));
    }
    public bool CanRevert(string id)=>state.Entries.TryGetValue(id,out var e)&&e.Previous!=null;
    public bool Pending(Plugin p)=>loaded.GetValueOrDefault(p.Info.Id)==p && state.Entries[p.Info.Id].Pending;
    public string[] Group(string id)=>state.Entries.Where(x=>x.Value.Batch==state.Entries[id].Batch).Select(x=>x.Key).ToArray();

    public PluginStore(string directory,IReadOnlyCollection<Plugin> external,Action<string> notify)
    {
        root=Path.GetFullPath(directory);
        versions=Path.Combine(root,"versions");
        index=Path.Combine(root,"installed.json");
        state=Read();
        var failed=new HashSet<Guid>();
        foreach(var (id,entry) in state.Entries)
        {
            try{loaded.Add(id,Open(id,entry.Current));}
            catch(Exception){failed.Add(entry.Batch);notify(id+" · 已安装包验证失败");}
        }
        foreach(var batch in failed)
        {
            var id=state.Entries.First(x=>x.Value.Batch==batch).Key;
            try{Restore(id,external);notify(id+" · 已撤销损坏的安装批次");}
            catch(Exception){notify(id+" · 自动恢复失败，已隔离异常插件");}
        }
        foreach(var p in loaded.Values.ToArray())
            if(external.Any(e=>e.Info.Id.Equals(p.Info.Id,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("用户目录与手工安装的插件冲突 · "+p.Info.Id);
    }

    State Read()
    {
        if(!File.Exists(index))return new(Guid.Empty,new());
        var saved=JsonSerializer.Deserialize<State>(File.ReadAllBytes(index));
        if(saved?.Entries==null||saved.Entries.Count>256||saved.Entries.Any(e=>e.Value?.Current==null))
            throw new InvalidDataException("插件目录索引无效");
        return saved;
    }

    string Location(Guid folder)=>Path.Combine(versions,folder.ToString("N"));
    Plugin Open(string id,Slot slot)
    {
        var plugin=new PluginPackage(Location(slot.Folder)).Verify();
        if(plugin.Info.Id!=id || plugin.Proof!.Digest!=slot.Digest || plugin.Proof.Fingerprint!=slot.Publisher)
            throw new InvalidDataException("插件与已确认的签名不一致");
        return plugin;
    }

    void Publish(Dictionary<string,Entry> entries,Dictionary<string,Plugin> next)
    {
        Directory.CreateDirectory(root);
        using var guard=new FileStream(Path.Combine(root,"writer.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        if(Read().Generation!=state.Generation)throw new IOException("插件目录已变化，请重新打开客户端");
        var update=new State(Guid.NewGuid(),entries);
        var temp=Path.Combine(root,update.Generation.ToString("N")+".tmp");
        try
        {
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                JsonSerializer.Serialize(file,update);
                file.Flush(true);
            }
            File.Move(temp,index,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
        var retired=state.Entries.Values.SelectMany(x=>new[]{x.Current,x.Previous}).OfType<Slot>()
            .Except(entries.Values.SelectMany(x=>new[]{x.Current,x.Previous}).OfType<Slot>()).ToList();
        state=update;
        loaded.Clear();
        foreach(var pair in next)loaded.Add(pair.Key,pair.Value);
        foreach(var slot in retired)
        {
            try
            {
                var path=Location(slot.Folder);
                var proof=new PluginPackage(path).Verify().Proof!;
                if(proof.Digest==slot.Digest && proof.Fingerprint==slot.Publisher)
                    StagedPlugin.Clean(versions,path);
            }
            catch(Exception){/* Leave damaged or locked content untouched. */}
        }
    }

    public Func<string,Marketplace.MarketRelease,bool>? Successor {get;set;}
    public void Review(IReadOnlyCollection<StagedPlugin> packages,IReadOnlyCollection<Plugin> external)
    {
        if(packages.Count is 0 or >16 || state.Entries.Count!=loaded.Count)
            throw new InvalidDataException("请选择 1 至 16 个包，并先修复损坏的插件");
        var proposed=new Dictionary<string,Plugin>(loaded);
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var staged in packages)
        {
            var candidate=staged.Plugin;
            var id=candidate.Info.Id;
            if(!seen.Add(id))throw new InvalidDataException("同一批次中有重复插件 "+id);
            if(loaded.TryGetValue(id,out var old))
            {
                if(candidate.Proof!.Fingerprint!=old.Proof!.Fingerprint &&
                    Successor?.Invoke(old.Proof.Fingerprint,Marketplace.MarketRelease.From(candidate,Marketplace.ReleaseSource.Archive))!=true)
                    throw new InvalidDataException("升级发布者与原包不同 · "+id);
                if(Version.Parse(candidate.Info.PluginVersion!)<=Version.Parse(old.Info.PluginVersion!))
                    throw new InvalidDataException("升级包须高于已安装版本 · "+id);
            }
            proposed[id]=candidate;
        }
        if(proposed.Count>256)throw new InvalidDataException("已达到插件数量上限");
        PluginDependencies.Validate(external.Concat(proposed.Values).ToList());
    }

    public void Install(IReadOnlyCollection<StagedPlugin> packages,IReadOnlyCollection<Plugin> external)
    {
        Review(packages,external);
        var entries=new Dictionary<string,Entry>(state.Entries);
        var next=new Dictionary<string,Plugin>(loaded);
        var moved=new List<string>();
        var batch=Guid.NewGuid();
        Directory.CreateDirectory(versions);
        try
        {
            foreach(var staged in packages)
            {
                var p=staged.Plugin;
                var id=p.Info.Id;
                var slot=new Slot(Guid.NewGuid(),p.Proof!.Digest,p.Proof.Fingerprint);
                var path=Location(slot.Folder);
                Directory.Move(staged.DirectoryPath,path);
                moved.Add(path);
                next[id]=Open(id,slot);
                entries[id]=new(slot,state.Entries.GetValueOrDefault(id)?.Current,batch,true);
            }
            PluginDependencies.Validate(external.Concat(next.Values).ToArray());
            Publish(entries,next);
        }
        catch
        {
            foreach(var path in moved)StagedPlugin.Clean(versions,path);
            throw;
        }
    }

    public void FirstResult(Plugin p,bool success,IReadOnlyCollection<Plugin> external)
    {
        if(!Pending(p))return;
        if(success)Confirm(p);else Restore(p.Info.Id,external);
    }

    public void Confirm(Plugin p)
    {
        if(!Pending(p))return;
        var id=p.Info.Id;
        var entries=new Dictionary<string,Entry>(state.Entries){[id]=state.Entries[id] with{Pending=false}};
        Publish(entries,new(loaded));
    }

    public void Restore(string id,IReadOnlyCollection<Plugin> external)
    {
        var entries=new Dictionary<string,Entry>(state.Entries);
        var next=new Dictionary<string,Plugin>(loaded);
        foreach(var key in Group(id))
        {
            if(entries[key].Previous is {} previous)
            {
                next[key]=Open(key,previous);
                entries[key]=new(previous,null,Guid.NewGuid(),false);
            }
            else {entries.Remove(key);next.Remove(key);}
        }
        PluginDependencies.Validate(external.Concat(next.Values).ToArray());
        Publish(entries,next);
    }

    public void Remove(string id,IReadOnlyCollection<Plugin> external)
    {
        var entries=new Dictionary<string,Entry>(state.Entries);
        var next=new Dictionary<string,Plugin>(loaded);
        if(!next.Remove(id))throw new InvalidDataException("找不到已安装插件");
        entries.Remove(id);
        PluginDependencies.Validate(external.Concat(next.Values).ToArray());
        Publish(entries,next);
    }
}
