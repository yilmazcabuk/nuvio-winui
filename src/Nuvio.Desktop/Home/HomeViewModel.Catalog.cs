using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Nuvio.Application.Catalog;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;

namespace Nuvio.Desktop.Home;

internal sealed class CatalogShelf(CatalogRow row) : ObservableObject
{
    public CatalogRow Row => row;
    public string Heading => row.Request.Catalog.Name ?? (row.Request.Catalog.Type == "series" ? UiStrings.Current[LabelKey.MediaSeries] : UiStrings.Current[LabelKey.MediaMovies]);
    public ObservableCollection<TitleCard> Items { get; } = [];
    public Visibility Visible => row.Finished && Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ActionVisible => row.Finished || row.Loading ? Visibility.Collapsed : Visibility.Visible;
    public Visibility Loading => row.Loading ? Visibility.Visible : Visibility.Collapsed;
    public string Action => row.Failed ? UiStrings.Current[LabelKey.ActionRetry] : UiStrings.Current[LabelKey.WindowsLoadMore];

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
    private CatalogFeed? activeFeed;
    private CatalogShelf? selectedShelf;
    private string? kind, genre;
    public event Action? CatalogFiltersChanged;

    public void FilterCatalogs(CatalogShelf? row, string? type, string? genreName)
    {
        if (ReferenceEquals(row, selectedShelf) && type == kind && genreName == genre && row != null &&
            type == null && genreName == null && ReferenceEquals(Results, row.Items))
        {
            // A retry can populate the existing collection without replacing the grid's item source.
            OnPropertyChanged(nameof(NoResults));
            return;
        }
        selectedShelf = row;
        kind = type;
        genre = genreName;
        if (!searching || !string.IsNullOrWhiteSpace(search)) return;
        FilterResults();
    }

    private IEnumerable<TitleCard> AdditionalCards() =>
        Tracked.Concat(Catalogs.SelectMany(s => s.Items)).Concat(Folders.SelectMany(f => f.Items));

    private IReadOnlyList<TitleCard> DiscoverCards()
    {
        if (selectedShelf != null && genre == null && kind == null) return selectedShelf.Items;
        if (selectedShelf == null && Tracked.Count == 0 && Catalogs.Count == 0 && Folders.Length == 0 &&
            genre == null && kind == null) return Shelf;
        var cards = selectedShelf != null ? selectedShelf.Items.AsEnumerable() :
            Shelf.Concat(AdditionalCards());
        var ids = new HashSet<(string, string)>();
        return cards.Where(card =>
        {
            var title = card.Entry.Title;
            return (kind == null || title.CatalogType() == kind) &&
                (genre == null || title.Genres.Contains(genre, StringComparer.OrdinalIgnoreCase)) &&
                (title.CatalogKey() is not { } key || ids.Add(key));
        }).ToArray();
    }
    private IReadOnlyList<LibraryTitle> matches = [];
    public IReadOnlyList<CatalogShelf> Catalogs { get; private set; } = [];

    private async void RefreshCatalogs()
    {
        if (ReferenceEquals(providers, catalog.Installed) || catalog.Streams.Pages is not { } pages) return;
        discovery?.Cancel();
        discovery?.Dispose();
        discovery = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        var ct = discovery.Token;
        loadingCatalogs = true;
        catalogFailed = false;
        NotifyLoadState();
        try { await LoadCatalogsAsync(pages, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or StreamDiscoveryException)
        {
            if (!ct.IsCancellationRequested) catalogFailed = true;
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                loadingCatalogs = false;
                NotifyLoadState();
            }
        }
    }

    private async Task LoadCatalogsAsync(CatalogPages pages, CancellationToken ct)
    {
        var installed = providers = catalog.Installed;
        remoteSearch = new(pages, providers);
        loadingManifests = installed.Any(item => item.Enabled && !item.ManifestLoaded);
        SearchProviders();
        if (loadingManifests)
        {
            try
            {
                await catalog.LoadMissingManifestsAsync(item =>
                {
                    // A query may have been entered before the profile finished loading.
                    if (HasQuery && item.Catalogs.Any(row => row.SupportsSearch)) SearchProviders();
                }, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                if (!ct.IsCancellationRequested) Error = "Could not save add-on catalogs. Your previous cache is intact.";
            }
            if (ct.IsCancellationRequested || installed != catalog.Installed) return;
            loadingManifests = false;
            NotifySearchState();
        }
        var feed = activeFeed = new CatalogFeed(pages, installed);
        var shelves = feed.Rows.ToDictionary(row => row, row => new CatalogShelf(row));
        selectedShelf = null;
        Catalogs = shelves.Values.ToArray();
        OnPropertyChanged(nameof(Catalogs));
        CatalogFiltersChanged?.Invoke();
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
                    NotifyLoadState();
                }
            }, ct);
            foreach (var shelf in Catalogs) shelf.Render();
            await load;
            ct.ThrowIfCancellationRequested();
            RefreshVisibleSearch();
            if (collections.Current.Collections.Length != 0) ProjectCollections();
            catalogFailed = feed.Rows.Any(r => r.Failed) || installed.Any(item => item.Enabled && !item.ManifestLoaded);
            await catalog.CacheAsync(installed, feed, ct);
            if (!ct.IsCancellationRequested && installed == catalog.Installed && feed.Rows.Count > 0)
                await ReloadAsync(preserveBanner: true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (!ct.IsCancellationRequested)
            {
                catalogFailed = true;
                if (Featured != null) Error = UiStrings.Current[LabelKey.WindowsLoadTitlesFailed];
            }
        }
    }

    public async void More(CatalogShelf shelf)
    {
        if (discovery == null || !Catalogs.Contains(shelf) || catalog.Streams.Pages is not { } pages) return;
        var ct = discovery.Token;
        try
        {
            var failed = shelf.Row.Failed;
            var page = shelf.Row.LoadAsync(pages, ct);
            shelf.Render();
            await page;
            ct.ThrowIfCancellationRequested();
            shelf.Render();
            RefreshVisibleSearch();
            if (collections.Current.Collections.Length > 0) ProjectCollections();
            if (failed && !shelf.Row.Failed && activeFeed != null && providers != null)
                await catalog.CacheAsync(providers, activeFeed, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (!ct.IsCancellationRequested) Error = "Couldn't save this catalog for offline use.";
        }
    }

    private int searchVersion;
    private bool loadingManifests, readingResults, searchFailed;
    private bool HasQuery => searching && !string.IsNullOrWhiteSpace(search);
    private bool SearchBusy => HasQuery && (readingResults || loadingManifests && remoteSearch?.HasSources != true);
    public Visibility SearchProgress => SearchBusy ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShowSearchScope => HasQuery && Results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string SearchScope => UiStrings.Current[matches.Count == 0 ? LabelKey.WindowsLocalResults : LabelKey.WindowsSearchResults];
    public Visibility SearchNotice => HasQuery && !SearchBusy && remoteSearch != null &&
        (!remoteSearch.HasSources || searchFailed && matches.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
    public string SearchMessage => UiStrings.Current[
        searchFailed || catalog.Installed.Any(item => item.Enabled && !item.ManifestLoaded)
            ? LabelKey.ComposeSearchEmptyFailedTitle
            : catalog.Current == null ? LabelKey.ComposeSearchEmptyNoActiveAddonsTitle
            : LabelKey.ComposeSearchEmptyNoSearchCatalogsTitle];

    private void NotifySearchState()
    {
        OnPropertyChanged(nameof(SearchProgress));
        OnPropertyChanged(nameof(SearchNotice));
        OnPropertyChanged(nameof(SearchMessage));
        OnPropertyChanged(nameof(NoResults));
    }

    private async void SearchProviders()
    {
        var version = ++searchVersion;
        matches = [];
        searchFailed = false;
        readingResults = HasQuery && remoteSearch?.HasSources == true;
        NotifySearchState();
        if (remoteSearch == null || discovery == null) return;
        var ct = discovery.Token;
        try
        {
            await remoteSearch.SearchAsync(searching ? search : "", (titles, failed) =>
            {
                if (ct.IsCancellationRequested || version != searchVersion) return;
                matches = titles;
                searchFailed = failed;
                FilterResults();
            }, ct, TimeSpan.FromMilliseconds(300));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            if (version == searchVersion && !ct.IsCancellationRequested)
            {
                readingResults = false;
                NotifySearchState();
            }
        }
    }

    private void RefreshVisibleSearch()
    {
        if (!searching) return;
        if (HasQuery) FilterResults();
        else CatalogFiltersChanged?.Invoke();
    }

    private TitleCard[] SearchCards()
    {
        // Keep saved state and local files first when a provider or folder repeats an existing title.
        IReadOnlyList<LibraryEntry> local = Tracked.Count == 0 && Catalogs.Count == 0 && Folders.Length == 0
            ? entries : (LibraryEntry[])[.. entries, .. AdditionalCards().Select(card => card.Entry)];
        return Cards(LibraryQuery.SearchCatalog(local, search, matches));
    }
}
