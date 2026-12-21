namespace GamePilot.Core.Players;

public static class PlayerSync
{
    // Always compare against the original editor baseline, even after another concurrent write.
    public static async Task<T?> Commit<T>(T original,T draft,Func<T,Task<T?>> write,Func<Task<T>> read,
        Func<T,T,T,Func<string,bool>?,Merge<T>> merge,Func<string,T,T,bool?> resolve) where T:class
    {
        var candidate=draft;
        for(var attempt=0;attempt<4;attempt++)
        {
            if(await write(candidate) is {} saved)return saved;
            if(attempt==3)break;
            var latest=await read();
            var result=merge(original,draft,latest,null);
            if(result.Conflicts.Count==0){candidate=result.Value;continue;}
            var choices=new Dictionary<string,bool>();
            foreach(var key in result.Conflicts)
            {
                if(resolve(key,draft,latest) is not bool mine)return null;
                choices[key]=mine;
            }
            candidate=merge(original,draft,latest,key=>choices[key]).Value;
        }
        throw new InvalidOperationException("Too many concurrent changes");
    }
}
