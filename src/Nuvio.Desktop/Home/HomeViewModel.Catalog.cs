using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Nuvio.Application.Catalog;
using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;

namespace Nuvio.Desktop.Home;

internal sealed class CatalogShelf(CatalogRow row) : ObservableObject
{
    public CatalogRow Row => row;
    public string Heading => row.Request.Catalog.Name ?? (row.Request.Catalog.Type == "series" ? "Series" : "Movies");
    public ObservableCollection<TitleCard> Items { get; } = [];
    public Visibility Visible => row.Finished && Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ActionVisible => row.Finished || row.Loading ? Visibility.Collapsed : Visibility.Visible;
    public Visibility Loading => row.Loading ? Visibility.Visible : Visibility.Collapsed;
    public string Action => row.Failed ? "Retry" : "Load more";

    public void Render()
    {
        // Append to the same collection so paging preserves the horizontal viewport.
        if (Items.Count > row.Titles.Count || Items.Where((card, index) => card.Entry.Title != row.Titles[index]).Any())
            Items.Clear();
        for (var i = Items.Count; i < row.Titles.Count; i++)
            Items.Add(new(new(row.Titles[i], null, null) { InLibrary = false }));
        OnPropertyChanged(string.Empty);
    }
}

internal sealed partial class HomeViewModel
{
    private IReadOnlyList<SavedCatalog>? providers;
    private CancellationTokenSource? discovery;
    private CatalogSearch? remoteSearch;
    private IReadOnlyList<LibraryTitle> matches = [];
    public IReadOnlyList<CatalogShelf> Catalogs { get; private set; } = [];

    private async void RefreshCatalogs()
    {
        if (ReferenceEquals(providers, catalog.Installed) || catalog.Streams.Pages is not { } pages) return;
        discovery?.Cancel();
        discovery?.Dispose();
        discovery = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        var ct = discovery.Token;
        providers = catalog.Installed;
        var feed = new CatalogFeed(pages, providers);
        remoteSearch = new(pages, providers);
        var shelves = feed.Rows.ToDictionary(row => row, row => new CatalogShelf(row));
        Catalogs = shelves.Values.ToArray();
        OnPropertyChanged(nameof(Catalogs));
        SearchProviders();
        try
        {
            var load = feed.LoadAsync(row =>
            {
                shelves[row].Render();
                if (Featured == null && feed.Banner != null)
                {
                    Shelf = shelves[row].Items.ToArray();
                    Select(0);
                    OnPropertyChanged(nameof(Populated));
                    OnPropertyChanged(nameof(Empty));
                }
            }, ct);
            foreach (var shelf in Catalogs) shelf.Render();
            await load;
            if (!ct.IsCancellationRequested && collections.Current.Collections.Length != 0) ProjectCollections();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    public async void More(CatalogShelf shelf)
    {
        if (discovery == null || !Catalogs.Contains(shelf) || catalog.Streams.Pages is not { } pages) return;
        var ct = discovery.Token;
        try
        {
            var page = shelf.Row.LoadAsync(pages, ct);
            shelf.Render();
            await page;
            if (!ct.IsCancellationRequested) { shelf.Render(); ProjectCollections(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private async void SearchProviders()
    {
        matches = [];
        if (remoteSearch == null || discovery == null) return;
        var ct = discovery.Token;
        try
        {
            await remoteSearch.SearchAsync(searching ? search : "", (titles, failed) =>
            {
                matches = titles;
                Results = Filter();
                OnPropertyChanged(nameof(Results));
                OnPropertyChanged(nameof(NoResults));
                if (failed) Error = "Some catalogs couldn't be searched. Available results are shown.";
            }, ct, TimeSpan.FromMilliseconds(300));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private TitleCard[] SearchCards()
    {
        var local = LibraryQuery.Search(entries, search);
        var seen = local.Select(e => e.Title.CatalogKey()).ToHashSet();
        return [.. Cards(local), .. matches.Where(t => seen.Add(t.CatalogKey()))
            .Select(t => new TitleCard(new(t, null, null) { InLibrary = false }))];
    }
}
