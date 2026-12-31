using System.Net;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private static async Task CheckPagingAsync(Window window, ProfileServices profile, Func<Func<bool>, Task> until,
        Action<bool, string> check)
    {
        var source = new PagingSource();
        using var addon = new AddonStreamProvider(source);
        var catalog = new ProfileCatalog(new(addon), source);
        var model = new HomeViewModel(profile.Library, catalog, profile.Saved, profile.Settings, null, profile.NextUp,
            Array.Empty<LibraryTitle>(), null, "Test", null, profile.Collections);
        var home = new HomeView(model, window.AppWindow.Id) { Width = 880, Height = 600 };
        try
        {
            await model.RestoreAsync();
            await model.ReloadAsync();
            window.Content = home;
            await until(() => home.IsLoaded && model.Catalogs.Count == 1 && model.Catalogs[0].Items.Count == 24);
            home.UpdateLayout();
            home.Feed.ChangeView(null, home.Feed.ScrollableHeight, null, true);
            var shelf = model.Catalogs.Single();
            await until(() => FindRow(home.Feed) is { } grid && ScrollPaging.Viewport(grid) is { ScrollableWidth: > 0 });
            var scroll = ScrollPaging.Viewport(FindRow(home.Feed)!)!;
            await Task.Delay(100);
            check(source.Paths.Count == 1, "Home does not prefetch another full shelf before horizontal scrolling");
            DesignGallery.CheckHovers(home.Shelves, "Catalog shelf", check);
            scroll.ChangeView(scroll.ScrollableWidth - 50, null, null, true);
            await until(() => shelf.Items.Count == 48);
            check(scroll.HorizontalOffset > 0 && source.Paths.Count == 2, "Approaching the end of a shelf appends one page in place");

            home.BrowseCatalog(new Button { DataContext = shelf }, new());
            home.Kinds.SelectedIndex = 1;
            home.UpdateLayout();
            var results = model.Results;
            var viewport = ScrollPaging.Viewport(home.ResultGrid)!;
            viewport.ChangeView(null, viewport.ScrollableHeight, null, true);
            await until(() => home.PageRetry.Visibility == Visibility.Visible);
            await Task.Delay(100);
            check(source.Paths.Count == 3 && model.Results.Count == 48 && viewport.VerticalOffset > 0,
                "Failed pagination keeps the current grid and waits for a retry");
            DesignGallery.CheckHover(home.PageRetry, "Catalog page retry", check);
            home.RetryResults(home.PageRetry, new());
            await until(() => model.Results.Count == 72);
            check(ReferenceEquals(results, model.Results) && viewport.VerticalOffset > 0 &&
                source.Paths[2] == source.Paths[3], "Retry uses the same cursor and preserves the filtered grid");
            check(home.Genres.Items.Contains("Comedy") && home.Kinds.SelectedIndex == 1,
                "Genres from another page become available without clearing the active type");
            home.UpdateLayout();
            viewport.ChangeView(null, viewport.ScrollableHeight, null, true);
            await until(() => shelf.Row.Finished);
            await Task.Delay(100);
            check(source.Paths.Count == 5 && home.PageRetry.Visibility == Visibility.Collapsed && !home.PageProgress.IsActive,
                "An empty final page stops requests and leaves no paging controls");

            home.Search("probe");
            await until(() => model.Results.Count == 24 && model.SearchProgress == Visibility.Collapsed);
            home.UpdateLayout();
            viewport = ScrollPaging.Viewport(home.ResultGrid)!;
            var search = model.Results;
            viewport.ChangeView(null, viewport.ScrollableHeight, null, true);
            await until(() => model.Results.Count == 48);
            check(ReferenceEquals(model.Results, search) && source.Paths.Last().EndsWith("search=probe&skip=24.json"),
                "Search scrolls through its own pages without restarting the query");
            home.Search("short");
            await until(() => model.Results.Count == 25);
            check(source.Paths.Last().EndsWith("search=short&skip=1.json") && model.Results.All(c => c.Name.StartsWith("short")),
                "Search fills a short viewport even when its first page cannot scroll");
        }
        finally
        {
            model.Cancel();
            window.Content = null;
        }

        static GridView? FindRow(DependencyObject node)
        {
            if (node is GridView { DataContext: CatalogShelf } row) return row;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                if (FindRow(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
            return null;
        }
    }

    private sealed class PagingSource : HttpMessageHandler, IProfileCatalogStore
    {
        internal readonly List<string> Paths = [];
        private bool fail = true;
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) => Task.FromResult<SavedCatalog?>(
            new("https://pages.test/manifest.json", Array.Empty<LibraryTitle>())
            {
                Catalogs = new[] { new AddonCatalog("movie", "films", false) { SupportsSkip = true, SupportsSearch = true } }
            });
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => Task.CompletedTask;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            await Task.Delay(40, ct);
            var skip = path.Contains("skip=") ? int.Parse(path.Split("skip=")[1].Split('.')[0]) : 0;
            if (skip == 48 && fail)
            {
                fail = false;
                return new(HttpStatusCode.ServiceUnavailable);
            }
            var prefix = path.Contains("search=short") ? "short" : path.Contains("search=") ? "probe" : "film";
            var count = skip >= 72 ? 0 : prefix == "short" && skip == 0 ? 1 : 24;
            var metas = Enumerable.Range(skip, count).Select(i => new
            {
                id = prefix + i, name = prefix + i, genres = new[] { skip == 48 ? "Comedy" : "Drama" }
            });
            return new() { Content = new StringContent(JsonSerializer.Serialize(new { metas })) };
        }
    }
}
