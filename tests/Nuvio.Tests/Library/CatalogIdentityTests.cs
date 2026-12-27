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

    private sealed class Snapshot(IReadOnlyList<LibraryTitle> titles) : IProfileCatalogStore
    {
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) =>
            Task.FromResult<SavedCatalog?>(new("https://addon.example/manifest.json", titles));

        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => throw new NotSupportedException();
    }

    public void Dispose() => profile.Delete(true);
}
