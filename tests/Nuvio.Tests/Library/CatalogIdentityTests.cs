using System.Text.Json;
using Nuvio.Application.Library;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Tests.Library;

public sealed class CatalogIdentityTests : IDisposable
{
    private readonly DirectoryInfo profile = Directory.CreateTempSubdirectory("nuvio-identity-");
    private readonly StreamOption stream = new("Direct", "", "https://media.example/video.mp4");
    private readonly Episode episode = new(" Ep:II ", 2, 4, "Second act");

    private BrowseLibrary Library() => new(new(new JsonLocalLibraryStore(profile.FullName)),
        new(new JsonPlaybackProgressStore(profile.FullName), TimeProvider.System), 1);

    [Fact]
    public async Task NativeSeriesMatchesDiscoveryWithoutRewritingWireValuesOrOpaqueIds()
    {
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var account = JsonSerializer.Deserialize<LibraryTitle>("""
            {"content_type":" SeRiEs ","content_id":" Show:X ","name":"Saved title"}
            """, json)!;
        var exact = new LibraryTitle(" Show:X ", "series", "Discovered title");
        var distinct = new LibraryTitle(" Show:x ", "SERIES", "Distinct case");
        var trimmed = new LibraryTitle("Show:X", "series", "Distinct spaces");
        var movie = new LibraryTitle(" Show:X ", "MoViE", "Film");
        var store = new Snapshot([exact, exact with { ContentType = "SERIES" }, distinct, trimmed, movie,
            new LibraryTitle("radio", "channel", "Unsupported")]);
        using var provider = new AddonStreamProvider(new NoNetwork());
        var catalog = new ProfileCatalog(new(provider), store);
        await catalog.RestoreAsync();
        Assert.Equal([exact, distinct, trimmed, movie], catalog.Discover([]));
        var discovered = catalog.Discover([account]);
        Assert.Equal([distinct, trimmed, movie], discovered);

        var library = Library();
        var session = library.CatalogPlayback(account, stream, episode).Session;
        Assert.Equal(" Show:X ", session.ParentMetaId);
        Assert.Equal(" Ep:II ", session.VideoId);
        var showProgress = PlaybackProgress.Capture(session, 9_000, 180_000, false, 1)!;
        var film = library.CatalogPlayback(movie, stream, null).Session;
        Assert.Equal(" Show:X ", film.VideoId);
        var filmProgress = PlaybackProgress.Capture(film, 15_000, 180_000, false, 2)!;
        var page = BrowseLibrary.Project([], [showProgress, filmProgress], [account], discovered);
        Assert.Same(account, page[0].Title);
        Assert.Same(showProgress, page[0].Progress);
        Assert.Null(page[1].Progress);
        Assert.Null(page[2].Progress);
        Assert.Same(filmProgress, page[3].Progress);
        Assert.False(page[3].InLibrary);
        Assert.Throws<ArgumentException>(() => library.CatalogPlayback(account, stream, null));
        Assert.Throws<ArgumentException>(() => library.CatalogPlayback(movie, stream, episode));

        var wire = JsonSerializer.SerializeToElement(account, json);
        Assert.Equal(" SeRiEs ", wire.GetProperty("content_type").GetString());
        Assert.Equal(" Show:X ", wire.GetProperty("content_id").GetString());
        Assert.False(wire.TryGetProperty("catalog_type", out _));
    }

    [Fact]
    public async Task EnabledCatalogArtworkSupplementsSavedMetadataWithoutChangingPlaybackOrStorage()
    {
        var saved = Saved();
        var show = new LibraryTitle("Show:1", "SeRiEs", "Saved series")
        {
            Background = "https://old.example/back", Poster = "https://old.example/cover"
        };
        await saved.AddAsync(show);
        var library = Library();
        var session = library.CatalogPlayback(show, stream, episode).Session;
        var checkpoint = PlaybackProgress.Capture(session, 9_000, 180_000, false, 1)!;
        await new JsonPlaybackProgressStore(profile.FullName).UpsertAsync(1, _ => checkpoint, default);

        var fresh = new LibraryTitle(show.ContentId, "series", "Catalog name")
        {
            Background = "https://new.example/back", Poster = "https://new.example/cover"
        };
        var ignored = fresh with { Background = "https://other.example/back", Poster = "https://other.example/cover" };
        var store = new Snapshot(
            [ignored with { ContentType = "movie" }, ignored with { ContentId = "show:1" },
             show with { Background = show.Poster, Poster = " " }],
            new SavedCatalog("https://disabled.example/manifest.json", [ignored]) { Enabled = false },
            new SavedCatalog("https://enabled.example/manifest.json", [fresh, ignored]));
        using var provider = new AddonStreamProvider(new NoNetwork());
        var catalog = new ProfileCatalog(new(provider), store);
        await catalog.RestoreAsync();
        var page = await library.LoadProfileAsync(catalog, saved, [], default);
        var entry = Assert.Single(page, item => item.InLibrary);
        Assert.Equal(fresh.Background, entry.CatalogBackdrop);
        Assert.Equal(fresh.Poster, entry.CatalogPoster);
        Assert.Equal(show.Name, entry.Title.Name);
        Assert.Equal(show.Background, entry.Title.Background);
        Assert.Equal(show.Poster, Assert.Single(await saved.ListAsync()).Poster);
        Assert.Equal(checkpoint, entry.Progress);
        Assert.Same(entry, Assert.Single(LibraryQuery.ContinueWatching(page)));
    }

    [Fact]
    public async Task DuplicateCatalogRowsFillMissingArtworkIndependentlyInProviderOrder()
    {
        var first = new LibraryTitle("show", "series", "First");
        var other = first with { Name = "Other", Background = "https://art.example/back" };
        var last = first with { Poster = "https://art.example/cover" };
        using var provider = new AddonStreamProvider(new NoNetwork());
        var catalog = new ProfileCatalog(new(provider), new Snapshot([first, other, last]));
        await catalog.RestoreAsync();
        var entry = Assert.Single(await Library().LoadProfileAsync(catalog, Saved(), [], default));
        Assert.False(entry.InLibrary);
        Assert.Same(first, entry.Title);
        Assert.Equal(other.Background, entry.CatalogBackdrop);
        Assert.Equal(last.Poster, entry.CatalogPoster);
        Assert.Equal(last.Poster, entry.Poster);
        Assert.Null(LibraryQuery.ContinuationThumbnail(entry, episode with { Thumbnail = "still" },
            new(WatchStyle: Domain.Settings.ContinueWatchingStyle.Wide)));
    }

    [Fact]
    public async Task CatalogsCompleteSparseSavedPreviewsWithoutChangingTheSyncedTitle()
    {
        var saved = new LibraryTitle("show", "SERIES", "My title") { Genres = ["Drama"], ReleaseInfo = "2016–2025" };
        var other = saved with
        {
            Name = "Provider title", Logo = "https://art.example/logo.png", Runtime = "65",
            ImdbRating = 8.6f, Genres = ["Mystery"], ReleaseInfo = "2016"
        };
        var last = other with { Logo = "https://unused.example/logo.png", Status = "Ended", Description = "Overview" };
        var wrong = last with { ContentType = "movie", Status = "Wrong" };
        using var provider = new AddonStreamProvider(new NoNetwork());
        var store = new Snapshot([wrong, other],
            new SavedCatalog("https://off.example/manifest.json", [last with { Status = "Off" }]) { Enabled = false },
            new SavedCatalog("https://on.example/manifest.json", [last]));
        var catalog = new ProfileCatalog(new(provider), store);
        await catalog.RestoreAsync();
        var entry = Assert.Single(await Library().LoadProfileAsync(catalog, Saved(), [saved], default), item => item.InLibrary);
        var preview = entry.Preview();
        Assert.Equal(saved.Name, preview.Name);
        Assert.Equal(saved.ReleaseInfo, preview.ReleaseInfo);
        Assert.Equal(saved.Genres, preview.Genres);
        Assert.Equal(other.Logo, preview.Logo);
        Assert.Equal("1h 5m", preview.Runtime);
        Assert.Equal(8.6f, preview.ImdbRating);
        Assert.Equal("Ended", preview.Status);
        Assert.Equal("Overview", preview.Description);
        Assert.Same(saved, entry.Title);
        Assert.Null(entry.Title.Status);
        Assert.Null(entry.Title.Logo);
        Assert.Same(saved, saved.FillPreview(wrong));
        Assert.Same(saved, saved.FillPreview(last with { ContentId = "Show" }));
    }

    [Fact]
    public async Task AlreadyShownOrBlankImagesDoNotCreateFallbackRequests()
    {
        var first = new LibraryTitle("movie", "movie", "Film")
        {
            Poster = "https://art.example/cover", Background = "https://art.example/back"
        };
        var repeat = first with { Background = " " + first.Background, Poster = first.Background };
        using var provider = new AddonStreamProvider(new NoNetwork());
        var catalog = new ProfileCatalog(new(provider), new Snapshot([repeat, first with { Background = " " }]));
        await catalog.RestoreAsync();
        var entry = Assert.Single(await Library().LoadProfileAsync(catalog, Saved(), [first], default));
        Assert.Same(first, entry.Title);
        Assert.Null(entry.CatalogBackdrop);
        Assert.Null(entry.CatalogPoster);
    }

    private SavedLibraryService Saved() =>
        new(new ProtectedLibraryStore(profile.FullName, bytes => bytes, bytes => bytes), 1, TimeProvider.System);

    [Theory]
    [InlineData("local")]
    [InlineData("radio")]
    [InlineData(" ")]
    [InlineData("movie/series")]
    public async Task UnsupportedAccountTypesKeepMetadataWithoutPlaybackOrProgress(string type)
    {
        var item = new LibraryTitle("ID", type, "Saved item");
        var library = Library();
        var film = library.CatalogPlayback(item with { ContentType = "MOVIE" }, stream, null);
        var progress = PlaybackProgress.Capture(film.Session, 12_000, 180_000, false, 10)!;
        var entry = Assert.Single(BrowseLibrary.Project([], [progress], [item]));
        Assert.Same(item, entry.Title);
        Assert.Null(entry.Title.CatalogType());
        Assert.Null(entry.Progress);
        Assert.Throws<ArgumentException>(() => library.CatalogPlayback(item, stream, null));
        Assert.Throws<ArgumentException>(() => library.CatalogPlayback(item, stream, episode));
        using var provider = new AddonStreamProvider(new NoNetwork());
        await Assert.ThrowsAsync<StreamDiscoveryException>(() =>
            new StreamDiscoveryService(provider).StreamsAsync("https://addon.example", type, item.ContentId));
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new Xunit.Sdk.XunitException("No network request is expected.");
    }

    private sealed class Snapshot(IReadOnlyList<LibraryTitle> titles, params SavedCatalog[] others) : IProfileCatalogStore
    {
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) =>
            Task.FromResult<SavedCatalog?>(new("https://addon.example/manifest.json", titles) { Others = others });

        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => throw new NotSupportedException();
    }

    public void Dispose() => profile.Delete(true);
}
