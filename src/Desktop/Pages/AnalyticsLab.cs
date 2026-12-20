namespace GamePilot;

partial class Shell
{
    bool labAvailable;
    LabSession? lab;
    System.Windows.Threading.DispatcherTimer? labTimer;
    string labStatus="等待新操作";

    void LabControls()
    {
        Setting("开发联调 · 仅本次运行",
            "另行开启后，每分钟空闲时向 127.0.0.1:5187 发送开启后的功能日汇总、版本和随机会话号。停止会清除待发数据，已接收记录在本机服务端保留最多 30 天。不会上传到云端。",
            Switch(lab!=null,()=>{
                if(lab!=null) EndLab();
                else if(Stats?.StartLab() is {} session)
                {
                    lab=session;
                    labStatus="等待新操作";
                    labTimer=new() {Interval=TimeSpan.FromMinutes(1)};
                    labTimer.Tick+=async (_,_)=>await SendLab();
                    labTimer.Start();
                }
                Render();
            }));
        if(lab!=null) Setting("本机上报",labStatus,ActionBtn("立即同步",()=>_=SendLab()));
    }

    void EndLab()
    {
        labTimer?.Stop();
        labTimer=null;
        lab=null;
        usage?.StopLab();
    }

    async Task SendLab()
    {
        if(lab is not {} session || closing) return;
        try
        {
            if(updating || !IdleForMaintenance()) labStatus="正在游戏或维护，空闲后再试";
            else
            {
                int sent=await session.SendAsync(new LoopbackEndpoint(),ReleaseFeed.Current,DateOnly.FromDateTime(DateTime.UtcNow));
                if(session!=lab) return;
                labStatus=sent==0 ? "暂无新快照" : $"本机服务已接收 {sent} 份快照";
            }
        }
        catch(Exception)
        {
            if(session!=lab) return;
            labStatus="本机服务未确认接收，稍后自动重试";
        }
        if(!closing && page=="设置" && settingsArea==SettingsArea.Privacy) Render();
    }
}
