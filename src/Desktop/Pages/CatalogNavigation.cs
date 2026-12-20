using System.Windows.Input;
using System.Windows.Controls.Primitives;
namespace GamePilot;

partial class Shell
{
    const int CatalogSize = 24;
    int catalogPage;
    double catalogOffset;
    TextBox? catalogSearch;
    System.Windows.Threading.DispatcherTimer? catalogDelay;
    static int CatalogColumns(double width) => Math.Clamp((int)(width / 235),3,6);

    void ReturnToCatalog()
    {
        Go("游戏库");
        screen.UpdateLayout();
        screen.ScrollToVerticalOffset(catalogOffset);
    }
    void LibraryKeys(object sender, KeyEventArgs e)
    {
        if (page == "游戏详情" && e.SystemKey == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt)
        {
            ReturnToCatalog();
            e.Handled = true;
        }
        if (page != "游戏库" || catalogSearch == null) return;
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            screen.ScrollToTop();
            catalogSearch.Focus();
            catalogSearch.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && catalogSearch.IsKeyboardFocused && catalogSearch.Text.Length > 0)
        {
            catalogSearch.Clear();
            e.Handled = true;
        }
    }

    void CheckCatalogLayout()
    {
        var original = games;
        games = Enumerable.Range(1,57).Select(i => new Game("preview-"+i,"Preview "+i,"",0,0,true)).ToList();
        try
        {
            catalogPage = 0;
            Go("游戏库");
            if (((UniformGrid)body.Children[^1]).Children.Count != CatalogSize) throw new InvalidOperationException("Catalog page limit");
            catalogPage = 2;
            Go("游戏库");
            if (((UniformGrid)body.Children[^1]).Children.Count != 9) throw new InvalidOperationException("Catalog page length");
            Details(games[52]);
            ReturnToCatalog();
            if (catalogPage != 2 || page != "游戏库") throw new InvalidOperationException("Lost library page");
            if (CatalogColumns(660)!=3 || CatalogColumns(1000)!=4 || CatalogColumns(1600)!=6)
                throw new InvalidOperationException("Catalog width");
            catalogPage = 0;
            filter = "Preview 37";
            Go("游戏库");
            if (((UniformGrid)body.Children[^1]).Children.Count != 1) throw new InvalidOperationException("Library search");
        }
        finally { games = original; catalogPage = 0; filter = ""; }
    }
}
