using GamePilot.Core.Adapters;

namespace GamePilot;
partial class Shell
{
    async Task CheckGamePages(string folder)
    {
        void Shot(string name)
        {
            var root=(FrameworkElement)Content;
            int width=name=="训练报告" ? 1200 : 960;
            root.Width=width; root.Height=1050;
            var size=new Size(width,1050);
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
            var bmp=new RenderTargetBitmap(width,1050,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var output=File.Create(Path.Combine(folder,name+".png"));
            encoder.Save(output);
        }
        foreach(var game in games)
        {
            OpenHud(game);
            await Task.WhenAll(pendingArt); pendingArt.Clear();
            if (!DrivingSource.Supports(game) && (HasLabel(body,"车速") || HasLabel(body,"赛段距离") || HasLabel(body,"转向")))
                throw new InvalidOperationException("Unexpected telemetry controls");
            if (game.Id=="690790") Shot("拉力赛HUD");
            var original=prefs.For(game.Id).Layout;
            prefs.For(game.Id).Layout=HudPlan.Recommend(game,prefs.Hud,HudModules(game,prefs.Hud));
            Render();
            if (!DrivingSource.Supports(game) && HudText(game,true).Contains("车速"))
                throw new InvalidOperationException("Unrelated telemetry in preview");
            if (game.Id=="323190") Shot("经营HUD");
            prefs.For(game.Id).Layout=original;
        }
        hudGame=null;
        if (!RallyEnabled) return;
        Go("训练报告");
        await LoadTraining(null);
        Shot("训练报告");
        if (training.Count>0)
        {
            if (!HasLabel(body,"逐弯复盘")) throw new InvalidOperationException("Missing training section");
            advancedMode=false; Render(); Shot("制动训练");
        }
        advancedMode=null;
    }
}
