using GamePilot.Sdk;
return Worker.Run(q =>
{
    var games = q.Games.Where(g => !g.Local && g.Bytes > 0).OrderByDescending(g => g.Bytes).ToList();
    string Size(long n) => $"{n / 1073741824.0:N1} GiB";
    return new Result(1, games.Count == 0 ? "暂无 Steam 容量记录" : $"{games.Count} 款游戏共占用 {Size(games.Sum(g => g.Bytes))}",
        games.Take(q.Player?.Get("count") switch{"3"=>3,"10"=>10,_=>5}).Select(g => new Metric(g.Name, Size(g.Bytes), g.Bytes / (double)games.Sum(x => x.Bytes))).ToArray());
});
