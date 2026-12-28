using System.Net;
using Nuvio.Application.Catalog;
using Nuvio.Application.Library;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Streams;
using Nuvio.Windows.Accounts;

namespace Nuvio.Tests.Library;

public sealed class ProfileCatalogTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("nuvio-catalog-");
    private ProtectedCatalogStore Store(string profile = "one") =>
        new(Path.Combine(temp.FullName, profile), DpapiProtector.Protect, DpapiProtector.Unprotect);
    private const string Both = """{"catalogs":[{"type":"series","id":"tv"},{"type":"movie","id":"featured"}]}""";

    [Fact]
    public async Task CachedSubtitleCapabilitiesSurvivePagingEditsAndOfflineRestore()
    {
        var handler = new Responses { Manifest = """
            {"resources":["subtitles","stream"],"idPrefixes":["tt"],"catalogs":[{"type":"movie","id":"featured"}]}
            """ };
        using var provider = new AddonStreamProvider(handler);
        var catalog = new ProfileCatalog(new(provider), Store());
        await catalog.ConnectAsync("https://mixed.test");
        var mixed = catalog.Current!;
        Assert.True(mixed.Subtitles!.Matches("movie", "tt1"));

        handler.Manifest = """{"resources":[{"name":"subtitle","types":["tv"]}]}""";
        await catalog.InstallAsync("https://subs.test", deferPages: true);
        Assert.Same(mixed, catalog.Current);
        Assert.True(catalog.Installed[0].SubtitleOnly);
        var feed = new CatalogFeed(catalog.Streams.Pages!, catalog.Installed);
        Assert.Single(feed.Rows);
        await feed.LoadAsync(_ => { }, default);
        await catalog.CacheAsync(catalog.Installed, feed, default);
        await catalog.MoveAsync(catalog.Installed[0], 1);
        await catalog.SetEnabledAsync(catalog.Installed[0], false);
        Assert.Null(catalog.Current);

        handler.Offline = true;
        var restored = new ProfileCatalog(new(provider), Store());
        await restored.RestoreAsync();
        await restored.LoadMissingManifestsAsync(_ => Assert.Fail("Unexpected manifest load"), default);
        Assert.Equal(4, handler.Calls);
        Assert.Null(restored.Current);
        Assert.False(restored.Installed[0].Enabled);
        Assert.True(restored.Installed[0].Subtitles!.Matches("movie", "tt1"));
        Assert.False(restored.Installed[0].Subtitles!.Matches("movie", "tmdb:1"));
        var subtitles = restored.Installed[1];
        Assert.True(subtitles.SubtitleOnly);
        Assert.True(subtitles.Subtitles!.Matches("series", "tt1:1:1"));
        Assert.False(subtitles.Subtitles.Matches("movie", "tt1"));
    }

    [Fact]
    public async Task ImportedAndRefreshedManifestsDistinguishUnknownFromUnavailableSubtitles()
    {
        var handler = new Responses { Manifest = """{"resources":["subtitles"]}""" };
        using var provider = new AddonStreamProvider(handler);
        var catalog = new ProfileCatalog(new(provider), Store());
        await Store().ReplaceAsync(new("https://subs.test", []), default);
        await catalog.RestoreAsync();
        var imported = Assert.Single(catalog.Installed);
        Assert.Null(imported.Subtitles);
        await catalog.LoadMissingManifestsAsync(item => Assert.Same(imported, item), default);
        Assert.True(imported.SubtitleOnly);
        Assert.True((await Store().ReadAsync(default))!.Subtitles!.Matches("movie", "tt1"));
        Assert.Null(catalog.Current);

        handler.Manifest = """{"resources":["stream"]}""";
        await catalog.InstallAsync(imported.Manifest);
        Assert.False(catalog.Current!.SubtitleOnly);
        Assert.False(catalog.Current.Subtitles!.Matches("movie", "tt1"));
        Assert.Empty((await Store().ReadAsync(default))!.Subtitles!.Resources);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task CatalogSurvivesOfflineRestartWithoutExposingConfiguration()
    {
        const string url = "https://addon.example/private-configuration/manifest.json";
        var handler = new Responses();
        using var provider = new AddonStreamProvider(handler);
        var first = new ProfileCatalog(new(provider), Store());
        await first.ConnectAsync(url);
        var data = File.ReadAllBytes(Path.Combine(temp.FullName, "one", "catalog.bin"));
        Assert.Equal(-1, data.AsSpan().IndexOf("private-configuration"u8));
        Assert.Equal(-1, data.AsSpan().IndexOf("Eclipse"u8));

        handler.Offline = true;
        var restarted = new ProfileCatalog(new(provider), Store());
        await restarted.RestoreAsync();
        Assert.Equal(2, handler.Calls);
        Assert.Equal(url, restarted.Current!.Manifest);
        Assert.Equal("Eclipse", Assert.Single(restarted.Discover([])).Name);
        var own = new LibraryTitle("one", "movie", "Own title");
        var series = new LibraryTitle("one", "series", "Show");
        Assert.Equal("cs", restarted.Current.OriginalLanguageFor(own));
        Assert.Null(restarted.Current.OriginalLanguageFor(series));
        Assert.Equal("fr", restarted.Current.OriginalLanguageFor(own with { OriginalLanguage = "fr" }));
        Assert.Empty(restarted.Discover([own, series]));
        var page = BrowseLibrary.Project([], [], [series], restarted.Discover([series]));
        Assert.True(page[0].InLibrary);
        Assert.False(page[1].InLibrary);
        Assert.Equal("Eclipse", page[1].Title.Name);
        Assert.Null(await Store("other").ReadAsync(default));

        await Assert.ThrowsAsync<StreamDiscoveryException>(() => restarted.ConnectAsync("https://other.example"));
        Assert.Equal(url, restarted.Current.Manifest);
        Assert.Equal(url, (await Store().ReadAsync(default))!.Manifest);
        await restarted.DisconnectAsync();
        Assert.Null(restarted.Current);
        Assert.Null(await Store().ReadAsync(default));
    }

    [Fact]
    public async Task ErrorObjectWithSuccessfulHttpStatusCannotReplaceASavedProvider()
    {
        var handler = new Responses();
        using var provider = new AddonStreamProvider(handler);
        var catalog = new ProfileCatalog(new(provider), Store());
        await catalog.ConnectAsync("https://usable.example");
        var original = catalog.Current!;
        handler.Manifest = """{"error":"invalid configuration"}""";
        await Assert.ThrowsAsync<StreamDiscoveryException>(() => catalog.ConnectAsync("https://broken.example"));
        Assert.Same(original, catalog.Current);
        var persisted = await Store().ReadAsync(default);
        Assert.Equal(original.Manifest, persisted!.Manifest);
        Assert.Equal("Eclipse", Assert.Single(persisted.Titles).Name);
    }

    [Fact]
    public async Task PartialRefreshKeepsOnlyFailedShelvesFromTheSameProvider()
    {
        var handler = new Responses { Manifest = Both };
        using var provider = new AddonStreamProvider(handler);
        var initial = new ProfileCatalog(new(provider), Store());
        await initial.ConnectAsync("https://addon.example/?config=one");
        Assert.Equal(["Show", "Eclipse"], initial.Discover([]).Select(title => title.Name));

        var restored = new ProfileCatalog(new(provider), Store());
        await restored.RestoreAsync();
        handler.Series = "{}";
        handler.Movies = """{"metas":[{"id":"next","name":"Sunrise"}]}""";
        await restored.ConnectAsync("https://addon.example/manifest.json?config=one");
        Assert.Equal(["Show", "Sunrise"], restored.Discover([]).Select(title => title.Name));
        var persisted = await Store().ReadAsync(default);
        Assert.Equal(["Show", "Sunrise"], persisted!.Titles.Select(title => title.Name));

        // A valid, empty response intentionally removes older results.
        handler.Series = """{"metas":[]}""";
        handler.Movies = "{}";
        await restored.ConnectAsync(persisted.Manifest);
        Assert.Equal("Sunrise", Assert.Single(restored.Discover([])).Name);
    }

    [Fact]
    public async Task CompleteFailureKeepsTheSnapshotButChangingConfigurationNeverReusesItsTitles()
    {
        var handler = new Responses { Manifest = Both };
        using var provider = new AddonStreamProvider(handler);
        var catalog = new ProfileCatalog(new(provider), Store());
        await catalog.ConnectAsync("https://addon.example/?config=one");
        var previous = catalog.Current!;
        handler.Series = handler.Movies = "{}";
        await Assert.ThrowsAsync<StreamDiscoveryException>(() => catalog.ConnectAsync(previous.Manifest));
        Assert.Same(previous, catalog.Current);
        Assert.Equal(2, (await Store().ReadAsync(default))!.Titles.Count);

        handler.Movies = """{"metas":[{"id":"next","name":"Sunrise"}]}""";
        await catalog.ConnectAsync("https://addon.example/?config=two");
        Assert.Equal("Sunrise", Assert.Single(catalog.Discover([])).Name);
        Assert.Equal("Sunrise", Assert.Single((await Store().ReadAsync(default))!.Titles).Name);
    }

    [Fact]
    public async Task CorruptCacheCanBeRemovedWithoutLoadingIt()
    {
        var dir = temp.CreateSubdirectory("one");
        await File.WriteAllBytesAsync(Path.Combine(dir.FullName, "catalog.bin"), [1, 2, 3]);
        await Assert.ThrowsAsync<InvalidDataException>(() => Store().ReadAsync(default));
        await Store().ReplaceAsync(null, default);
        Assert.Null(await Store().ReadAsync(default));
    }

    [Fact]
    public async Task InterruptedUpdateKeepsLastGoodCatalog()
    {
        var initial = new SavedCatalog("https://first.example/manifest.json", []);
        await Store().ReplaceAsync(initial, default);
        using var cancellation = new CancellationTokenSource();
        var interrupted = new ProtectedCatalogStore(Path.Combine(temp.FullName, "one"), data =>
        {
            cancellation.Cancel();
            return DpapiProtector.Protect(data);
        }, DpapiProtector.Unprotect);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            interrupted.ReplaceAsync(new("https://other.example/manifest.json", []), cancellation.Token));
        Assert.Equal(initial.Manifest, (await Store().ReadAsync(default))!.Manifest);
    }

    [Fact]
    public async Task InstalledOrderAndDisabledStateSurviveOfflinePerProfile()
    {
        var handler = new Responses();
        using var provider = new AddonStreamProvider(handler);
        var catalog = new ProfileCatalog(new(provider), Store());
        await catalog.InstallAsync("https://one.test");
        await catalog.InstallAsync("https://two.test");
        await catalog.InstallAsync("https://one.test/manifest.json");
        Assert.Equal(2, catalog.Installed.Count);
        await catalog.SetEnabledAsync(catalog.Installed[1], false);
        Assert.False(catalog.Installed[1].Enabled);
        await catalog.MoveAsync(catalog.Installed[1], 0);
        Assert.False(catalog.Installed[0].Enabled);
        await catalog.InstallAsync("https://one.test", deferPages: true);
        Assert.False(catalog.Installed[0].Enabled);
        handler.Offline = true;
        await Assert.ThrowsAsync<StreamDiscoveryException>(() => catalog.InstallAsync("https://two.test"));
        var restored = new ProfileCatalog(new(provider), Store());
        await restored.RestoreAsync();
        Assert.False(restored.Installed[0].Enabled);
        Assert.Equal("https://two.test/manifest.json", restored.Current!.Manifest);
        Assert.Single(restored.Discover([]));
        Assert.Null(await Store("two").ReadAsync(default));
        await restored.RemoveAsync(restored.Current);
        Assert.Null(restored.Current);
        Assert.Empty(restored.Discover([]));
        await restored.SetEnabledAsync(restored.Installed[0], true);
        Assert.Equal("https://one.test/manifest.json", restored.Current!.Manifest);
    }

    [Fact]
    public async Task DeferredInstallationRestoresExactShelvesAndRejectsRemovedProviders()
    {
        var handler = new Responses { Manifest = Both };
        using var provider = new AddonStreamProvider(handler);
        var catalog = new ProfileCatalog(new(provider), Store());
        await catalog.InstallAsync("https://example.test", deferPages: true);
        Assert.Equal(1, handler.Calls);
        var installed = catalog.Installed;
        var feed = new Nuvio.Application.Catalog.CatalogFeed(catalog.Streams.Pages!, installed);
        await feed.LoadAsync(_ => { }, default);
        await catalog.CacheAsync(installed, feed, default);
        var restart = new ProfileCatalog(new(provider), Store());
        await restart.RestoreAsync();
        var cached = new Nuvio.Application.Catalog.CatalogFeed(restart.Streams.Pages!, restart.Installed);
        Assert.Equal(2, cached.Rows.Count);
        Assert.All(cached.Rows, row => Assert.Equal(row.Request.Catalog.Type, Assert.Single(row.Titles).CatalogType()));
        await catalog.DisconnectAsync();
        await catalog.CacheAsync(installed, feed, default);
        Assert.Null(await Store().ReadAsync(default));
    }

    [Fact]
    public async Task SearchOnlyCatalogIsQueriedOnlyWhenSearching()
    {
        var handler = new Responses { Manifest = """
            {"catalogs":[{"type":"movie","id":"find","extraRequired":["search"]}]}
            """ };
        using var provider = new AddonStreamProvider(handler);
        var catalog = new ProfileCatalog(new(provider), Store());
        await catalog.InstallAsync("https://search.test", deferPages: true);
        var pages = catalog.Streams.Pages!;
        Assert.Empty(new Nuvio.Application.Catalog.CatalogFeed(pages, catalog.Installed).Rows);
        var search = new Nuvio.Application.Catalog.CatalogFeed(pages, catalog.Installed, "eclipse");
        await search.LoadAsync(_ => { }, default);
        Assert.Equal(2, handler.Calls);
        Assert.Equal("Eclipse", Assert.Single(Assert.Single(search.Rows).Titles).Name);
        await catalog.CacheAsync(catalog.Installed, search, default);
        Assert.Empty((await Store().ReadAsync(default))!.Titles);
    }

    [Fact]
    public async Task ImportedAddonsRecoverSearchBeforeSlowerProvidersFinish()
    {
        var transport = new ImportedAddons();
        using var provider = new AddonStreamProvider(transport);
        var catalog = new ProfileCatalog(new(provider), Store());
        await Store().ReplaceAsync(new SavedCatalog("https://slow.test", [new("old", "movie", "Offline")])
        {
            Others =
            [
                new("https://v3-cinemeta.strem.io", []),
                new("https://stream.test", []),
                new("https://disabled.test", []) { Enabled = false }
            ]
        }, default);
        await catalog.RestoreAsync();
        var snapshot = catalog.Installed;
        var search = new CatalogSearch(catalog.Streams.Pages!, snapshot);
        Assert.False(search.HasSources);
        var searchable = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovery = catalog.LoadMissingManifestsAsync(item =>
        {
            if (item.Catalogs.Any(c => c.SupportsSearch)) searchable.TrySetResult();
        }, default);
        await searchable.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(recovery.IsCompleted);
        Assert.True(search.HasSources);
        Assert.Equal("Offline", Assert.Single(catalog.Discover([])).Name);
        IReadOnlyList<LibraryTitle> found = [];
        await search.SearchAsync("Planet Earth", (titles, failed) =>
        {
            Assert.False(failed);
            found = titles;
        }, default);
        Assert.Equal(["movie", "series"], found.Select(t => t.ContentType));
        transport.Slow.SetResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        await recovery;
        Assert.Same(snapshot, catalog.Installed);
        Assert.Equal(5, transport.Requests.Count);
        Assert.DoesNotContain(transport.Requests, uri => uri.Host == "disabled.test");

        var restart = new ProfileCatalog(new(provider), Store());
        await restart.RestoreAsync();
        Assert.Equal([false, true, true, false], restart.Installed.Select(item => item.ManifestLoaded));
        Assert.Empty(restart.Installed[1].Titles); // Search results never become the home cache.
        Assert.False(restart.Installed[3].Enabled);
        await restart.RemoveAsync(restart.Installed[0]);
        await restart.LoadMissingManifestsAsync(_ => Assert.Fail("Unexpected manifest load"), default);
        Assert.Equal(5, transport.Requests.Count);
        Assert.Equal(2, new CatalogFeed(restart.Streams.Pages!, restart.Installed, "planet").Rows.Count);
    }

    [Fact]
    public async Task RemovingAnImportedProviderSuppressesLateManifestResults()
    {
        var transport = new ImportedAddons();
        using var provider = new AddonStreamProvider(transport);
        var catalog = new ProfileCatalog(new(provider), Store());
        await Store().ReplaceAsync(new("https://slow.test", []), default);
        await catalog.RestoreAsync();
        var request = catalog.LoadMissingManifestsAsync(_ => Assert.Fail("Obsolete provider"), default);
        Assert.Single(transport.Requests);
        await catalog.RemoveAsync(catalog.Installed[0]);
        transport.Slow.SetResult(ImportedAddons.Searchable());
        await request;
        Assert.Empty(catalog.Installed);
        Assert.Null(await Store().ReadAsync(default));
    }

    private sealed class ImportedAddons : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        public TaskCompletionSource<HttpResponseMessage> Slow { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public static HttpResponseMessage Searchable() => Json("""
            {"catalogs":[
                {"type":"movie","id":"top","extra":[{"name":"search","isRequired":false}]},
                {"type":"series","id":"top","extraSupported":["search"]}
            ]}
            """);
        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            Requests.Add(uri);
            if (uri.Host == "slow.test") return Slow.Task;
            return Task.FromResult(uri.AbsoluteUri switch
            {
                "https://stream.test/manifest.json" => Json("""{"resources":["stream"]}"""),
                "https://v3-cinemeta.strem.io/manifest.json" => Searchable(),
                "https://v3-cinemeta.strem.io/catalog/movie/top/search=Planet%20Earth.json" or
                "https://v3-cinemeta.strem.io/catalog/series/top/search=Planet%20Earth.json" =>
                    Json("""{"metas":[{"id":"tt123","name":"Planet Earth"}]}"""),
                _ => throw new Xunit.Sdk.XunitException("Unexpected provider request")
            });
        }
    }

    [Fact]
    public async Task PrePagingProfilesKeepTheirOfflineShelfWithoutGuessingEndpoints()
    {
        var handler = new Responses { Offline = true };
        using var provider = new AddonStreamProvider(handler);
        var catalog = new ProfileCatalog(new(provider), Store());
        await Store().ReplaceAsync(new SavedCatalog("https://example.test/manifest.json",
            [new("old", "movie", "Before")]), default);
        await catalog.RestoreAsync();
        var feed = new Nuvio.Application.Catalog.CatalogFeed(catalog.Streams.Pages!, catalog.Installed);
        await feed.LoadAsync(_ => { }, default);
        Assert.True(Assert.Single(feed.Rows).Finished);
        Assert.Equal("Before", feed.Banner!.Name);
        Assert.Equal(0, handler.Calls);
    }

    private sealed class Responses : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public bool Offline { get; set; }
        public string Manifest { get; set; } =
            """{"id":"demo","name":"Demo","catalogs":[{"type":"movie","id":"featured"}]}""";
        public string Movies { get; set; } = """{"metas":[{"name":"Eclipse","id":"one","type":"movie","language":"cs"}]}""";
        public string Series { get; set; } = """{"metas":[{"name":"Show","id":"one","type":"series"}]}""";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            if (Offline) throw new HttpRequestException();
            var path = request.RequestUri!.AbsolutePath;
            var body = path.EndsWith("/manifest.json", StringComparison.Ordinal) ? Manifest
                : path.EndsWith("/catalog/series/tv.json", StringComparison.Ordinal) ? Series : Movies;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    public void Dispose() => temp.Delete(true);
}
