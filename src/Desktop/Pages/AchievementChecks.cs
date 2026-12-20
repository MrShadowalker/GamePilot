namespace GamePilot;
partial class Shell
{
    // Exercise WPF button handlers with in-memory data during --preview only.
    void CheckAchievementPrivacy()
    {
        var original = games;
        games = [new("123", "Fixture", "", 0, 0)];
        book = new("Fixture", "Advice", [], new Dictionary<string, string> { ["a"] = "Secret tip" });
        loadedApp = achievementGame = "123";
        achievements = [new("a", "Title A", "Condition A", true, false),
                        new("b", "Title B", "Condition B", true, null),
                        new("c", "Title C", "Condition C", true, true)];
        Go("成就攻略");
        static IEnumerable<Button> Buttons(DependencyObject root)
        {
            if (root is Button button) yield return button;
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
                foreach (var item in Buttons(child)) yield return item;
        }
        void Click(string label) => Buttons(body).First(b => HasLabel(b, label))
            .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        void Verify(bool a, bool b, bool c)
        {
            if (HasLabel(body, "Condition A") != a || HasLabel(body, "Condition B") != b ||
                HasLabel(body, "Condition C") != c || !HasLabel(body, "隐藏"))
                throw new InvalidOperationException("Achievement spoiler state");
        }
        Verify(false, false, true);
        Click("查看此项"); Verify(true, false, true);
        Click("本地攻略");
        if (!HasLabel(body, "Secret tip")) throw new InvalidOperationException("Guide not shown");
        Click("再次隐藏"); Verify(false, false, true);
        if (HasLabel(body, "Secret tip") || expanded.Contains("a")) throw new InvalidOperationException("Guide spoiler");
        book = null;
        Click("揭晓全部隐藏成就"); Verify(true, true, true);
        Click("收起全部隐藏成就"); Verify(false, false, false);
        games = original;
        achievements.Clear();
        loadedApp = achievementGame = null;
        visibility.Clear();
        expanded.Clear();
    }
}
