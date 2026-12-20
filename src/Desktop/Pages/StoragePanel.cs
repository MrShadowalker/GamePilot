namespace GamePilot;

partial class Shell
{
    bool generalSettings, cacheBusy;
    string cacheStatus = "只清理已安装版本的完整下载包和未修改的解压副本";
    ProgressBar? downloadBar;
    double downloadPercent;
    void SettingsTabs()
    {
        var tabs = Row();
        foreach (var general in new[] { false,true })
        {
            bool selected = general == generalSettings;
            var b = Button(Text(general ? "常规与路径" : "更新与恢复",14,selected ? lime : fg,selected),
                () => { generalSettings = general; screen.ScrollToTop(); Render(); },selected ? "#304026" : hover,15,36);
            Append(tabs,b,general ? 8 : 0);
        }
        body.Children.Add(tabs);
        body.Children.Add(Gap(18));
    }

    async Task CacheAction(bool clean, bool automatic = false)
    {
        if (cacheBusy || (preview && clean)) return;
        if (clean && (updating || !IdleForMaintenance()))
        {
            if (!automatic) { cacheStatus = "请等待游戏、采集或下载结束后再清理"; UpdateView(); }
            return;
        }
        cacheBusy = true;
        try
        {
            if (automatic)
            {
                await Task.Delay(6500,token.Token);
                if (closing || !IdleForMaintenance() || transfer != null || Mutex.TryOpenExisting(InstallState.UpgradeGate,out _)) return;
            }
            var r = await Task.Run(() => UpdateCache.Scan(UpdateHandoff.Cache,ReleaseFeed.Current,clean));
            cacheStatus = (clean ? "已释放 " : "可释放 ") + $"{r.Bytes/1048576d:N2} MB   ·   {r.Packages} 个安装包" +
                (r.Skipped == 0 ? "" : $"   ·   已跳过 {r.Skipped} 项");
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { cacheStatus = "保留未处理的缓存   ·   " + e.Message; }
        finally { cacheBusy = false; UpdateView(); }
    }

    void StoragePanel()
    {
        void Card(string title,string summary,string hint,StackPanel actions)
        {
            var box = new StackPanel();
            box.Children.Add(Pair(Text(title,16,fg,true),actions));
            box.Children.Add(Gap(5));
            var label = Text(summary,14); label.TextWrapping = TextWrapping.Wrap;
            box.Children.Add(label); box.Children.Add(Gap(6));
            var detail = Text(hint,13,sub); detail.TextWrapping = TextWrapping.Wrap;
            box.Children.Add(detail);
            body.Children.Add(Box(box,card,12,18)); body.Children.Add(Gap(14));
        }
        var files = Row();
        Append(files,ActionBtn("立即备份",MakeBackup));
        Append(files,ActionBtn("恢复备份",RestoreBackup));
        Append(files,Small("\uE8B7","打开备份目录",() => { if (!preview) Open(store!.Backups); }));
        string summary = "尚无快照";
        try
        {
            var backups = new DirectoryInfo(Path.Combine(local,"backups"));
            if (backups.Exists)
            {
                var copies = backups.GetFiles("*.gpbackup");
                if (copies.Length > 0) summary = $"最近备份   {copies.Max(b => b.LastWriteTime):yyyy-MM-dd HH:mm}   ·   共 {copies.Length} 份";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { summary = "无法读取备份目录"; }
        Card("备份与恢复",summary,"含设置、时长和驾驶档案。恢复前自动留存快照，不含游戏存档和原始遥测。",files);
        var cache = Row();
        Append(cache,ActionBtn("扫描",() => _ = CacheAction(false)));
        Append(cache,ActionBtn("清理缓存",() => _ = CacheAction(true)));
        Card("更新缓存",cacheStatus,"更新成功后自动清理。保留续传文件、回退版本、数据库与个人备份。",cache);
        bool managed = home.StartsWith(UpdateHandoff.Installation.Versions + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
        var folder = Row();
        Append(folder,ActionBtn("打开目录",() => Open(managed ? InstallState.Programs : home)));
        Line(managed ? "标准安装   ·   已启用启动恢复" : "独立运行   ·   下次更新时迁移",managed ? InstallState.Programs : home,folder);
    }
}
