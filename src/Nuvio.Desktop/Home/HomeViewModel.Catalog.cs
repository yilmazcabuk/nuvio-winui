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
    public string Id { get; } = HomeRow.Key("catalog", $"{row.Request.Manifest}\n{row.Request.Catalog.Type}\n{row.Request.Catalog.Id}");
    internal bool IsExplicitlyTrending => Matches("trending");
    internal bool IsTrending => IsExplicitlyTrending || Matches("popular") || row.Request.Catalog.Id == "top";
    private bool Matches(string term) => row.Request.Catalog.Id.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        row.Request.Catalog.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
    public string Heading { get; private set; } = row.Request.Catalog.Name?.Trim() is { Length: > 0 } name
        ? name : MediaType(row);
    public ObservableCollection<TitleCard> Items { get; } = [];
    public Visibility Visible => row.Finished && Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility RetryVisible => row.Failed && !row.Loading ? Visibility.Visible : Visibility.Collapsed;
    public Visibility Loading => row.Loading ? Visibility.Visible : Visibility.Collapsed;
    public bool CanPage => row.Request.Catalog.SupportsSkip && !row.Finished && !row.Failed && !row.Loading;

    private static string MediaType(CatalogRow row) =>
        UiStrings.Current[row.Request.Catalog.Type == "series" ? LabelKey.MediaSeries : LabelKey.MediaMovies];

    public static Dictionary<CatalogRow, CatalogShelf> Create(IReadOnlyList<CatalogRow> rows)
    {
        // Resolve names before pages arrive so Home, Discover and accessibility labels stay in sync.
        var shelves = rows.ToDictionary(row => row, row => new CatalogShelf(row));
        QualifyDuplicates(MediaType);
        // Manifest paths and queries can contain account credentials.
        QualifyDuplicates(row => Uri.TryCreate(row.Request.Manifest, UriKind.Absolute, out var uri) ? uri.Authority : "");

        // Multiple configurations can share a host. Also reserve Discover's all-catalogs option.
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { UiStrings.Current[LabelKey.DiscoverCatalog] };
        foreach (var shelf in shelves.Values)
        {
            var heading = shelf.Heading;
            for (var i = 2; !used.Add(shelf.Heading); i++) shelf.Heading = $"{heading} ({i})";
        }
        return shelves;

        void QualifyDuplicates(Func<CatalogRow, string> qualifier)
        {
            foreach (var group in shelves.Values.GroupBy(shelf => shelf.Heading, StringComparer.OrdinalIgnoreCase))
            {
                if (group.Count() == 1) continue;
                foreach (var shelf in group)
                {
                    var suffix = qualifier(shelf.Row);
                    if (suffix.Length > 0 && !shelf.Heading.Equals(suffix, StringComparison.OrdinalIgnoreCase))
                        shelf.Heading += $" · {suffix}";
                }
            }
        }
    }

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
        return cards.Where(MatchesDiscovery).Where(card =>
            card.Entry.Title.CatalogKey() is not { } key || ids.Add(key)).ToArray();
    }

    private bool MatchesDiscovery(TitleCard card) =>
        (kind == null || card.Entry.Title.CatalogType() == kind) &&
        (genre == null || card.Entry.Title.Genres.Contains(genre, StringComparer.OrdinalIgnoreCase));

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
        var shelves = CatalogShelf.Create(feed.Rows);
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
            if (collections.Current.Collections.Length != 0 || Settings.Current.Home.BannerSource != "automatic")
                ProjectCollections();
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

    private int nextShelf;
    private bool pagingQuery;
    public event Action? PagingChanged;
    public event Action? CatalogPageAdded;
    private bool MatchesFilter(CatalogShelf shelf) => (selectedShelf == null || selectedShelf == shelf) &&
        (kind == null || kind == shelf.Row.Request.Catalog.Type);
    public bool Paging => searching && (HasQuery ? pagingQuery : Catalogs.Any(s => MatchesFilter(s) && s.Row.Loading));
    public bool CanRetryPage => searching && (HasQuery ? remoteSearch?.CanRetry == true :
        Catalogs.Any(s => MatchesFilter(s) && s.Row.Failed && !s.Row.Loading));

    public async void PageResults(bool retry = false)
    {
        if (!searching || Paging || Lifetime.IsCancellationRequested || discovery == null) return;
        if (!HasQuery)
        {
            // Rotate through applicable shelves when browsing all catalogs, one page at a time.
            for (var i = 0; i < Catalogs.Count; i++)
            {
                var index = (nextShelf + i) % Catalogs.Count;
                var shelf = Catalogs[index];
                if (!MatchesFilter(shelf) || !(retry ? shelf.Row.Failed : shelf.CanPage)) continue;
                nextShelf = index + 1;
                PageShelf(shelf, retry);
                break;
            }
            return;
        }
        if (readingResults || remoteSearch == null || !(retry ? remoteSearch.CanRetry : remoteSearch.CanPage)) return;
        var version = searchVersion;
        var ct = discovery.Token;
        pagingQuery = true;
        PagingChanged?.Invoke();
        try
        {
            await remoteSearch.LoadNextAsync((titles, failed) =>
            {
                if (ct.IsCancellationRequested || version != searchVersion) return;
                var start = matches.Count;
                matches = titles;
                searchFailed = failed;
                AppendResults(titles.Skip(start).Select(title => new TitleCard(new(title, null, null) { InLibrary = false })));
                NotifySearchState();
            }, ct, retry);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || version != searchVersion) { }
        finally
        {
            if (version == searchVersion && !ct.IsCancellationRequested)
            {
                pagingQuery = false;
                PagingChanged?.Invoke();
            }
        }
    }

    // A second provider's first page may already be visible. Append new matches below it,
    // keeping the current containers, selection and scroll position intact.
    private void AppendResults(IEnumerable<TitleCard> additions)
    {
        if (Results is ObservableCollection<TitleCard> current && !ReferenceEquals(current, selectedShelf?.Items))
        {
            var known = current.Select(card => card.Entry.Title.CatalogKey()).ToHashSet();
            foreach (var card in additions)
                if (card.Entry.Title.CatalogKey() is { } key && known.Add(key)) current.Add(card);
        }
        OnPropertyChanged(nameof(NoResults));
        OnPropertyChanged(nameof(SearchScope));
        OnPropertyChanged(nameof(ShowSearchScope));
    }

    public async void PageShelf(CatalogShelf shelf, bool retry = false)
    {
        if (discovery == null || !Catalogs.Contains(shelf) || catalog.Streams.Pages is not { } pages ||
            shelf.Row.Loading || !(retry ? shelf.Row.Failed : shelf.CanPage)) return;
        var ct = discovery.Token;
        try
        {
            var count = shelf.Items.Count;
            var first = shelf.Items.FirstOrDefault();
            var page = shelf.Row.LoadAsync(pages, ct);
            if (!page.IsCompleted)
            {
                shelf.Render();
                PagingChanged?.Invoke();
            }
            await page;
            ct.ThrowIfCancellationRequested();
            shelf.Render();
            if (!shelf.Row.Failed && (count != shelf.Items.Count || first != shelf.Items.FirstOrDefault()))
            {
                if (collections.Current.Collections.Length > 0 || Settings.Current.Home.BannerSource != "automatic")
                    ProjectCollections(refreshResults: false);
                if (searching && !HasQuery && MatchesFilter(shelf))
                {
                    // Retrying a failed first page can replace an offline snapshot.
                    if (first != null && first != shelf.Items.FirstOrDefault()) FilterResults();
                    else AppendResults(shelf.Items.Skip(count).Where(MatchesDiscovery));
                }
                CatalogPageAdded?.Invoke();
            }
            PagingChanged?.Invoke();
            if (retry && !shelf.Row.Failed && activeFeed != null && providers != null)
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
        pagingQuery = false;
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
                PagingChanged?.Invoke();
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
