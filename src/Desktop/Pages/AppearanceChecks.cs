namespace GamePilot;
partial class Shell
{
    static void PreviewMark(string folder,bool art)
    {
        var mark=new FlightMark(art) { Width=460,Height=136 };
        var root=new Border { Child=mark,Background=Brush("#16151E") };
        var size=new Size(560,212);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        byte[]? original=null;
        bool changed=false;
        foreach (int index in new[] { 0,5,18 })
        {
            mark.Sample(index*40);
            root.UpdateLayout();
            var frame=new RenderTargetBitmap(560,212,96,96,PixelFormats.Pbgra32);
            frame.Render(root);
            byte[] pixels=new byte[560*212*4];
            frame.CopyPixels(pixels,560*4,0);
            original ??= pixels;
            if (index==5) changed=!pixels.SequenceEqual(original);
            if (index==18 && (!changed || !pixels.SequenceEqual(original)))
                throw new InvalidOperationException("Brand animation must move and return to rest");
            if (art)
            {
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(frame));
                using var image=File.Create(Path.Combine(folder,$"mark-{index}.png"));
                png.Save(image);
            }
        }
    }

    async Task CheckPageChanges(string folder)
    {
        await CheckGamePages(folder);
        PreviewMark(folder,false);
        PreviewMark(folder,true);
        var image=new RenderTargetBitmap(460,215,96,96,PixelFormats.Pbgra32);
        if (Picture(image,false).Stretch!=Stretch.Uniform || Picture(image,true).Stretch!=Stretch.Uniform)
            throw new InvalidOperationException("Cover artwork must fit without cropping");
        if (games.Count == 0) return;
        var root = (FrameworkElement)Content;
        var first = games[0];
        var timings = new List<double>();
        selected = first.Id;
        Go("游戏详情");
        foreach (bool art in new[] { true, false })
        {
            OpenSettings(SettingsArea.Appearance);
            var choices = body.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Single(x=>x.Children.Count==2);
            ((Button)choices.Children[art ? 1 : 0]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (glitch != art || prefs.Glitch != art || selected != first.Id || page != "设置" || settingsArea != SettingsArea.Appearance)
                throw new InvalidOperationException("Theme changed navigation");
            for (int pass=0;pass<6;pass++)
            foreach (string name in new[]{"首页","游戏库","游戏详情"})
            {
                var timer = Stopwatch.StartNew();
                Go(name);
                root.UpdateLayout();
                timer.Stop();
                if (pass>0) timings.Add(timer.Elapsed.TotalMilliseconds);
                if (page!=name || Motion) throw new InvalidOperationException("Offscreen navigation");
            }
            await Task.WhenAll(pendingArt);
            pendingArt.Clear();
        }
        timings.Sort();
        File.WriteAllText(Path.Combine(folder,"layout.txt"),
            $"Offscreen render and layout, excluding deferred artwork and composition. n={timings.Count} median={timings[timings.Count/2]:F2} ms p95={timings[(int)Math.Ceiling(timings.Count*.95)-1]:F2} ms");
    }
}
