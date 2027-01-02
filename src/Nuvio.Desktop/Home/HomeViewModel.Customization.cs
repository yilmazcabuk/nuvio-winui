using System.Security.Cryptography;
using System.Text;
using Nuvio.Application.Downloads;
using Nuvio.Application.Localization;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

internal sealed record HomeRow(string Id, string Heading, object? Source = null)
{
    // Never put provider URLs, credentials, local paths or user-entered labels into settings.
    internal static string Key(string prefix, string value) =>
        prefix + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 16));
}

internal sealed class DownloadCard(Guid id, Nuvio.Application.Library.LibraryEntry entry) : TitleCard(entry)
{
    public Guid DownloadId => id;
}

internal sealed partial class HomeViewModel
{
    private TitleCard[]? featuredSource;
    private string sourceId = "automatic";
    internal IReadOnlyList<TitleCard> FeaturedItems => featuredSource ?? Shelf;
    internal CollectionShelf? DownloadShelf { get; private set; }
    internal DownloadQueue? DownloadQueue { get; set; }

    private void RefreshFeaturedSource()
    {
        var source = Settings.Current.Home.BannerSource;
        if (source != sourceId) SelectedIndex = 0;
        sourceId = source;
        IEnumerable<TitleCard>? selected = source switch
        {
            "automatic" => null,
            "library" => Shelf.Where(card => card.Entry.InLibrary),
            "trending" => Catalogs.Where(shelf => shelf.IsTrending).OrderByDescending(shelf => shelf.IsExplicitlyTrending)
                .SelectMany(shelf => shelf.Items).DistinctBy(card => card.Entry.Title.CatalogKey()),
            _ => Catalogs.FirstOrDefault(shelf => shelf.Id == source)?.Items.AsEnumerable() ??
                Folders.FirstOrDefault(shelf => shelf.Id == source)?.Items
        };
        // Use the normal feed while a chosen add-on is loading or unavailable.
        featuredSource = selected?.Take(8).Select(card => card.Entry.InLibrary ? card :
            Find(card.Entry) is { } current ? new TitleCard(current) : card).ToArray();
        if (featuredSource?.Length == 0) featuredSource = null;
        if (SelectedIndex >= FeaturedItems.Count) SelectedIndex = 0;
    }

    internal IEnumerable<HomeRow> RowOptions()
    {
        var ui = UiStrings.Current;
        yield return new("recent", ui[LabelKey.ComposeSettingsPageContinueWatching]);
        yield return new("upcoming", ui[LabelKey.UpcomingSectionTitle]);
        yield return new("saved", ShelfName);
        foreach (var view in PinnedViews)
            yield return new(view.Id, view.Heading, view);
        foreach (var folder in Folders)
            yield return new(folder.Id, folder.Heading, folder);
        if (TrackingName.Length != 0) yield return new("tracked", TrackingName);
        foreach (var shelf in Catalogs) yield return new(shelf.Id, shelf.Heading, shelf);
    }

    private IEnumerable<TitleCard> GenreCards() => Shelf.Concat(AdditionalCards());

    internal IEnumerable<HomeRow> ExtraRowOptions()
    {
        yield return new("downloads", UiStrings.Current[LabelKey.ComposeSettingsRootDownloadsTitle]);
        yield return new("unwatched", UiStrings.Current[LabelKey.LibraryWatchedFilterUnwatched]);
        foreach (var genre in GenreCards().SelectMany(card => card.Entry.Title.Genres)
            .Where(genre => !string.IsNullOrWhiteSpace(genre)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase))
            yield return new(HomeRow.Key("genre", genre.ToUpperInvariant()), genre);
    }

    internal IEnumerable<HomeRow> VisibleRows()
    {
        var options = Settings.Current.Home;
        return options.Arrange(RowOptions().Concat(Extras()), row => row.Id);

        IEnumerable<HomeRow> Extras()
        {
            if (options.Includes("downloads") && DownloadShelf != null)
                yield return new("downloads", DownloadShelf.Heading, DownloadShelf);
            if (options.Includes("unwatched"))
            {
                var titles = Shelf.Where(card => card.Entry.InLibrary && !card.Entry.WasWatched).ToArray();
                var heading = UiStrings.Current[LabelKey.LibraryWatchedFilterUnwatched];
                if (titles.Length > 0) yield return new("unwatched", heading, new CollectionShelf(heading, titles, "unwatched"));
            }
            if (!options.Rows.Contains("genre-", StringComparison.Ordinal)) yield break;
            var enabled = options.Rows.Split(',').ToHashSet();
            foreach (var row in ExtraRowOptions().Where(row => row.Id.StartsWith("genre-", StringComparison.Ordinal) && enabled.Contains(row.Id)))
            {
                var titles = GenreCards().Where(card => card.Entry.Title.Genres.Contains(row.Heading, StringComparer.OrdinalIgnoreCase))
                    .DistinctBy(card => (card.Entry.Title.ContentType, card.Entry.Title.ContentId)).ToArray();
                if (titles.Length > 0) yield return row with { Source = new CollectionShelf(row.Heading, titles, row.Id) };
            }
        }
    }

    private int downloadsVersion;
    internal async void RefreshDownloads()
    {
        var version = ++downloadsVersion;
        if (Lifetime.IsCancellationRequested || DownloadQueue == null) return;
        if (!Settings.Current.Home.Includes("downloads"))
        {
            if (DownloadShelf != null) SetDownloads(null);
            return;
        }
        try
        {
            var items = await DownloadQueue.ListAsync(Lifetime);
            if (Lifetime.IsCancellationRequested || version != downloadsVersion) return;
            var titles = items.Where(item => item.Status == DownloadStatus.Completed).Reverse().Select(item =>
            {
                var session = item.Session;
                var kind = session.SeasonNumber == null ? "movie" : "series";
                var title = new Nuvio.Domain.Accounts.LibraryTitle(session.ParentMetaId, kind, session.Title);
                var entry = new Nuvio.Application.Library.LibraryEntry(title, null, null) { InLibrary = false };
                if (session.IsCatalog && Find(entry) is { } current)
                    entry = current with { Title = current.Title with { Name = session.Title } };
                return new DownloadCard(item.Id, entry);
            }).ToArray();
            SetDownloads(titles.Length == 0 ? null : new(UiStrings.Current[LabelKey.ComposeSettingsRootDownloadsTitle], titles, "downloads"));
        }
        catch (OperationCanceledException) when (Lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or DownloadException)
        {
            if (!Lifetime.IsCancellationRequested && version == downloadsVersion) Error = "Couldn’t load downloaded videos.";
        }
    }

    private void SetDownloads(CollectionShelf? value)
    {
        DownloadShelf = value;
        OnPropertyChanged(nameof(DownloadShelf));
        OnPropertyChanged(nameof(Populated));
        NotifyLoadState();
    }
}
