using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Catalog;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private async Task CheckHomeEditorAsync(Grid root, Action<bool, string> check)
    {
        ShowPage(HomeTab);
        var film = new LibraryTitle("movie-1", "movie", "Featured example") { Genres = ["Drama"] };
        var rows = CatalogShelf.Create(new[] { new CatalogRow(new("https://example.test/private/manifest.json",
            new("movie", "trending", false) { Name = "Trending" }), new[] { film }) }).Values.ToArray();
        var catalog = rows.Single();
        catalog.Render();
        model.SetCatalogFixture(rows);
        var home = new HomeCustomization { Rows = $"-{catalog.Id},saved", BannerSource = catalog.Id };
        var editor = new HomeCustomizationPanel { Width = 420, Value = home };
        editor.Configure(model, true);
        var scroll = new ScrollViewer { Content = editor, Height = 560 };
        root.Children.Add(scroll);
        try
        {
            await Task.Delay(180);
            root.UpdateLayout();
            var list = (ListView)editor.FindName("Rows");
            var template = (Grid)((ListViewItem)list.ContainerFromIndex(0)).ContentTemplateRoot;
            check(list.CanReorderItems && list.AllowDrop && !catalog.Id.Contains("private") &&
                ((CheckBox)template.Children[1]).IsChecked == false && editor.Value == home,
                "The Home editor restores hidden rows without copying manifest URLs into preferences");
            new ButtonAutomationPeer(template.Children.OfType<Button>().Single(button => button.Tag is "down")).Invoke();
            await Task.Delay(100);
            check(editor.Value.Rows.StartsWith($"saved,-{catalog.Id},", StringComparison.Ordinal),
                "Moving a hidden catalogue retains its visibility setting");
            ((ComboBox)editor.FindName("Genre")).SelectedIndex = 0;
            new ButtonAutomationPeer((Button)editor.FindName("Pin")).Invoke();
            await Task.Delay(100);
            check(editor.Value.Rows.Contains("genre-", StringComparison.Ordinal), "Pinning a genre adds it to the Home draft");
        }
        finally { root.Children.Remove(scroll); }
        await model.Settings.SaveAsync(model.Settings.Current with { Home = editor.Value });
        model.ApplySettings();
        UpdateLayout();
        check(model.Featured?.Name == film.Name && !rowHosts.ContainsKey(catalog.Id) &&
            rowHosts.Values.Any(host => host.Content is CollectionShelf { Heading: "Drama" }) &&
            model.Catalogs.Single() == catalog && KeyboardAccelerators.Count == 0,
            "A hidden Home catalogue can still supply the banner, Discover and a pinned genre");
    }
}
