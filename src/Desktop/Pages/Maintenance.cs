namespace GamePilot;

partial class Shell
{
    string[]? updateArgs;
    CancellationTokenSource? transfer;
    TextBlock? statusLabel;
    bool rollback, updating, restoreDialog, autoPending;
    string updateStatus = "启动时可自动检查，游戏中推迟安装";
    ReleaseInfo? release;
    string? downloaded;
    public void RequestCheck()
    {
        if (!closing && prefs.CheckUpdates && !rollback && !autoPending && !updating && downloaded == null)
            _ = CheckRelease(true);
    }

    void BeginUpdates()
    {
        timer.Tick += (_, _) =>
        {
            if (closing || !autoPending || updating || rollback || !IdleForMaintenance()) return;
            autoPending = false;
            if (downloaded == null && prefs.DownloadUpdates) _ = Download(true);
            else if (downloaded != null && prefs.InstallUpdates) Install();
        };
        if (updateArgs != null && !rollback) _ = CacheAction(true,true);
        if (prefs.CheckUpdates && !rollback) _ = CheckRelease(true);
    }
    static bool IsRunning(string name)
    {
        var list = Process.GetProcessesByName(name);
        foreach (var process in list) process.Dispose();
        return list.Length > 0;
    }
    bool IdleForMaintenance() => !closing && !busy && !restoreDialog && !bridgeBusy &&
        importingFiles.Count == 0 && captures.Count == 0 && !games.Any(g => g.Running) &&
        !new[]{"dirtrally2","WRC","ForzaHorizon5"}.Any(IsRunning) &&
        Detect.Running(games).Count == 0;

    void UpdateView()
    {
        if (!closing && page == "设置") Render();
    }
    async Task CheckRelease(bool automatic)
    {
        if (updating || preview) return;
        updating = true;
        release = null; downloaded = null; autoPending = false;
        updateStatus = "正在核对签名和版本…"; UpdateView();
        try
        {
            var info = await ReleaseFeed.Check(prefs.PreviewChannel,token.Token);
            if (closing) return;
            release = info.Newer ? info : null;
            updateStatus = release == null ? $"已是最新版本   ·   {DateTime.Now:HH:mm} 已检查" :
                $"发现 v{info.Version}   ·   {info.Size/1048576.0:N1} MB   ·   {info.Notes}";
            if (release != null)
            {
                notice.Text = $"有新版本 v{info.Version}，设置 → 软件更新";
                autoPending = automatic && prefs.DownloadUpdates;
                if (autoPending) updateStatus += "   ·   等待空闲时下载";
            }
        }
        catch (Exception ex) { updateStatus = ex.Message; }
        finally { updating = false; UpdateView(); }
    }
    async Task Download(bool automatic)
    {
        if (updating || release == null || preview) return;
        updating = true; updateStatus = "正在下载并验证安装包…"; UpdateView();
        try
        {
            var info = release;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token.Token);
            limit.CancelAfter(TimeSpan.FromMinutes(15));
            downloadPercent = 0;
            transfer = limit;
            UpdateView();
            var progress = new Progress<long>(bytes =>
            {
                if (transfer != limit || closing) return;
                updateStatus = $"正在下载 v{info.Version}    {bytes * 100d/info.Size:F0}%    {bytes/1048576d:F2} / {info.Size/1048576d:F2} MB";
                downloadPercent = bytes * 100d/info.Size;
                if (downloadBar != null) downloadBar.Value = downloadPercent;
                if (statusLabel != null) statusLabel.Text = updateStatus;
            });
            downloaded = await Task.Run(() => ReleaseFeed.Fetch(info,UpdateHandoff.Cache,limit.Token,progress));
            updateStatus = $"v{info.Version} 已校验   ·   安装前自动备份";
            autoPending = automatic && prefs.InstallUpdates;
            if (autoPending) updateStatus += "   ·   等待空闲后自动重启";
        }
        catch (OperationCanceledException) { updateStatus = "下载已暂停，已保留进度"; }
        catch (Exception ex) { updateStatus = "下载未完成，可重试。 " + ex.Message; }
        finally { transfer = null; updating = false; UpdateView(); }
    }
    void Install()
    {
        if (release == null || downloaded == null || updating || preview) return;
        try
        {
            if (!IdleForMaintenance()) throw new IOException("游戏或同步进行中，请稍后安装。");
            history.Flush();
            store!.Backup("upgrade");
            string exe = ReleaseFeed.Stage(release,downloaded,UpdateHandoff.Cache);
            if (!IdleForMaintenance()) throw new IOException("当前有活动会话，已推迟。");
            UpdateHandoff.Start(exe,!IsVisible);
            Quit();
        }
        catch (Exception ex) { updateStatus = ex.Message; UpdateView(); }
    }
    async void MakeBackup()
    {
        if (preview) return;
        try
        {
            history.Flush();
            var path=store!.Backup();
            notice.Text = "已创建本地备份";
            Render();
            if(Stats is {} sdk)
            {
                long ticket=sdk.Generation;
                sdk.Attempt(Feature.BackupManual);
                try
                {
                    await Task.Run(()=>LocalStore.Inspect(path));
                    if(!closing && ticket==sdk.Generation) sdk.Success(Feature.BackupManual);
                }
                catch
                {
                    if(!closing && ticket==sdk.Generation) sdk.Fail(Feature.BackupManual,Failure.Format);
                    if(!closing) notice.Text="备份已生成，但未通过读取校验";
                }
            }
        }
        catch (Exception ex) { Stats?.Fail(Feature.BackupManual,Failure.Storage); Error("未能备份",ex); }
    }
    void RestoreBackup()
    {
        if (preview || updating || restoreDialog) return;
        try
        {
            restoreDialog = true;
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "GamePilot (*.gpbackup)|*.gpbackup",
                Title = "恢复可信的本地备份", InitialDirectory = store!.Backups };
            if (dialog.ShowDialog(this) != true) return;
            var b = LocalStore.Inspect(dialog.FileName);
            if (MessageBox.Show(this,$"将替换设置、{b.Plays.Count} 条时长记录及 {b.Drivers.Runs.Count} 场驾驶摘要。\n" +
                "自动保留恢复前的备份并重启。仅使用自己信任的备份。继续吗？","恢复数据",MessageBoxButton.YesNo,
                MessageBoxImage.Warning,MessageBoxResult.No) != MessageBoxResult.Yes) return;
            restoreDialog = false;
            if (!IdleForMaintenance() || updating) throw new IOException("请等游戏和同步结束后恢复。");
            history.Flush();
            var before = store.Restore(dialog.FileName);
            try { UpdateHandoff.Launch(Environment.ProcessPath!,"--restored",Environment.ProcessId.ToString()).Dispose(); }
            catch { store.Restore(before); throw; }
            Quit();
        }
        catch (Exception e) { Error("恢复未完成",e); }
        finally { restoreDialog = false; }
    }
    void Maintenance()
    {
        var actions = Row();
        var check = ActionBtn(updating ? "处理中…" : "检查更新", () => _ = CheckRelease(false));
        check.IsEnabled = !updating;
        if (transfer != null) Append(actions,ActionBtn("暂停下载",() => transfer?.Cancel()));
        else Append(actions,check);
        bool partial = release != null && File.Exists(Path.Combine(UpdateHandoff.Cache,release.Hash + ".partial"));
        if (!updating && release != null)
            Append(actions,downloaded == null ? ActionBtn(partial ? "继续下载" : "下载更新",() => _ = Download(false),true)
                : ActionBtn("安装并重启",Install,true));
        var content = new StackPanel();
        var title = Row();
        title.Children.Add(Text($"GamePilot   v{ReleaseFeed.Current}",18,fg,true));
        Append(title,Box(Text(prefs.PreviewChannel ? "测试通道" : "正式通道",12,lime,true),"#304026",6,6));
        content.Children.Add(Pair(title,actions));
        content.Children.Add(Gap(6));
        var status = Text(updateStatus,13,sub); status.TextWrapping = TextWrapping.Wrap;
        statusLabel = status;
        content.Children.Add(status);
        downloadBar = null;
        if (transfer != null)
        {
            content.Children.Add(Gap(10));
            downloadBar = new ProgressBar { Value = downloadPercent, Height = 5, Foreground = Brush(lime), Background = Brush(dim), BorderThickness = new Thickness(0) };
            content.Children.Add(downloadBar);
        }
        body.Children.Add(Box(content,card,12,18));
        SettingsHeading("自动更新");
        void Toggle(string name,string description,bool value,Action toggle)
        {
            var btn = Switch(value, () =>
            {
                if (updating) return;
                toggle(); autoPending = false; Save(); Render();
            });
            btn.ToolTip = (value ? "已开启，点击关闭" : "已关闭，点击开启") + " · " + name;
            System.Windows.Automation.AutomationProperties.SetName(btn,name + (value ? " 已开启" : " 已关闭"));
            btn.IsEnabled = !updating;
            Setting(name,description,btn);
        }
        Toggle("启动检查","打开 GamePilot 时检查新版本。关闭后也会停用自动下载和安装。",prefs.CheckUpdates,() => {
            prefs.CheckUpdates = !prefs.CheckUpdates;
            if (!prefs.CheckUpdates) prefs.DownloadUpdates = prefs.InstallUpdates = false;
        });
        Toggle("空闲下载","游戏和采集结束后自动下载并校验更新包。",prefs.DownloadUpdates,() => {
            prefs.DownloadUpdates = !prefs.DownloadUpdates;
            if (prefs.DownloadUpdates) prefs.CheckUpdates = true; else prefs.InstallUpdates = false;
        });
        Toggle("自动安装并重启","安装前备份数据，完成后重新启动 GamePilot。",prefs.InstallUpdates,() => {
            prefs.InstallUpdates = !prefs.InstallUpdates;
            if (prefs.InstallUpdates) prefs.DownloadUpdates = prefs.CheckUpdates = true;
        });
        SettingsHeading("发布通道");
        Toggle("测试通道","提前体验测试版本。关闭时使用正式通道。",prefs.PreviewChannel,() => {
            prefs.PreviewChannel = !prefs.PreviewChannel; release = null; downloaded = null;
            updateStatus = "通道已切换，请重新检查";
        });
        SettingsHeading("安装位置");
        InstallationFolder();
    }
}
