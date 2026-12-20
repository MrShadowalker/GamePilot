namespace GamePilot;
partial class Shell
{
    async Task CheckPageChanges(string folder)
    {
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
