using Nuvio.Application.Library;
using Nuvio.Application.Party;
using Nuvio.Application.Plugins;
using Nuvio.Application.Profiles;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Party;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Streams;

public sealed class StreamSourcesTests
{
    private static readonly LibraryTitle Show = new("show", "series", "Series");

    [Fact]
    public async Task SubtitleOnlyAddonsReceiveNeitherEpisodeNorStreamQueries()
    {
        var provider = new Provider();
        var catalog = new ProfileCatalog(new(provider), new InstalledProviders(new("subs", [])
        {
            ManifestLoaded = true,
            Subtitles = new([new([], [])], SubtitleOnly: true),
            Others = [new("video", [])]
        }));
        await catalog.RestoreAsync();
        using var plugins = new ProfilePlugins(provider, provider);
        var sources = new StreamSources(catalog, plugins, TimeProvider.System);
        Assert.Equal("video", catalog.Current!.Manifest);
        var episode = Assert.Single(await sources.EpisodesAsync(Show, default));
        Assert.Equal("video-video", episode.VideoId);
        Assert.Equal("video:video-video", Assert.Single(await sources.FindAsync(Show, null, episode, default)).Name);
        Assert.Equal(1, provider.Calls);
    }

    private sealed class InstalledProviders(SavedCatalog snapshot) : IProfileCatalogStore
    {
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) => Task.FromResult<SavedCatalog?>(snapshot);
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlayerReloadRefreshesOnlyTheDisplayedEpisode(bool next)
    {
        var fixture = new Provider();
        var catalog = new ProfileCatalog(new(fixture), fixture);
        using var plugins = new ProfilePlugins(fixture, fixture);
        await catalog.InstallAsync("one");
        Episode[] order = [new("first", 1, 1, ""), new("last", 1, 2, "")];
        var menu = new PlaybackSources(new(catalog, plugins, new Clock()), Show, null, order[0], order, DateTimeOffset.UnixEpoch);
        await menu.LoadAsync(false, default);
        await menu.LoadAsync(true, default);
        await menu.LoadAsync(next, default);
        Assert.Equal(2, fixture.Calls);
        var refreshed = await menu.LoadAsync(next, default, refresh: true);
        Assert.Equal(next ? "one:last" : "one:first", Assert.Single(refreshed).Name);
        Assert.Equal(3, fixture.Calls);
        await menu.LoadAsync(false, default);
        await menu.LoadAsync(true, default);
        Assert.Equal(3, fixture.Calls);
    }

    [Fact]
    public async Task PlayerMenuKeepsEpisodeIdentitiesAcrossReloadAndSeasonBoundary()
    {
        var fixture = new Provider();
        var catalog = new ProfileCatalog(new(fixture), fixture);
        using var plugins = new ProfilePlugins(fixture, fixture);
        await catalog.InstallAsync("one");
        var sources = new StreamSources(catalog, plugins, TimeProvider.System);
        var now = DateTimeOffset.UnixEpoch;
        Episode[] order = [new("first", 1, 1, ""), new("last", 1, 2, ""),
            new("premiere", 2, 1, "") { Released = now.AddMinutes(1) }];
        var menu = new PlaybackSources(sources, Show, null, order[0], order, now);
        Assert.Equal("one:first", Assert.Single(await menu.LoadAsync(false, default)).Name);
        Assert.Equal("one:last", Assert.Single(await menu.LoadAsync(true, default)).Name);
        var finale = menu.Advance(now);
        Assert.Equal(order[1], finale.Current);
        Assert.Null(finale.Next);
        Assert.Empty(await finale.LoadAsync(true, default));
        Assert.Equal(order[2], menu.Advance(now.AddMinutes(1)).Next);
        var conflict = new PlaybackSources(sources, Show, null, order[0],
            [order[0], order[1], order[1] with { VideoId = "other" }], now);
        Assert.Null(conflict.Next);
    }

    [Fact]
    public async Task PartyUsesOnlyTheGuestsUniqueEpisodeIdAndSkipsAmbiguousCatalogs()
    {
        var fixture = new Provider();
        var catalog = new ProfileCatalog(new(fixture), fixture);
        using var plugins = new ProfilePlugins(fixture, fixture);
        await catalog.InstallAsync("local");
        await catalog.InstallAsync("ambiguous");
        var sources = new StreamSources(catalog, plugins, TimeProvider.System);
        var media = new PartyMedia("series", "show", "series", "Series · S01E02", 1, 2);
        var requested = media.RequestedEpisode()!;
        Assert.Equal(Show, media.CatalogEntry().Title);
        Assert.Null(media.CatalogEntry().File);
        Assert.Empty(requested.VideoId);
        Assert.Empty(await sources.EpisodesAsync(Show, default, requested with { Number = 3 }));
        var match = Assert.Single(await sources.EpisodesAsync(Show, default, requested));
        Assert.Equal("local-video", match.VideoId);
        Assert.Equal("local:local-video", Assert.Single(await sources.FindAsync(Show, null, match, default)).Name);
        Assert.Equal(1, fixture.Calls);
        await catalog.SetEnabledAsync(catalog.Installed[1], false);
        Assert.Empty(await sources.EpisodesAsync(Show, default, requested));
    }

    [Fact]
    public async Task ResolvesProviderLocalIdsAndSkipsAmbiguousOrDisabledSources()
    {
        var fixture = new Provider();
        var catalog = new ProfileCatalog(new(fixture), fixture);
        using var plugins = new ProfilePlugins(fixture, fixture);
        foreach (var name in new[] { "one", "two", "ambiguous", "stream-only", "off" })
            await catalog.InstallAsync(name);
        await catalog.SetEnabledAsync(catalog.Installed[0], false);
        var sources = new StreamSources(catalog, plugins, TimeProvider.System);
        var results = await sources.FindAsync(Show, null, new("shared", 1, 2, ""), default);
        Assert.Equal(["stream-only:shared", "two:two-video", "one:one-video"], results.Select(r => r.Name));
    }

    [Fact]
    public async Task RefreshDuringEpisodeOrStreamLoadInvalidatesLateResults()
    {
        var fixture = new Provider();
        var catalog = new ProfileCatalog(new(fixture), fixture);
        using var plugins = new ProfilePlugins(fixture, fixture);
        await catalog.InstallAsync("pending");
        var sources = new StreamSources(catalog, plugins, TimeProvider.System);
        var episodes = sources.EpisodesAsync(Show, default);
        var options = sources.FindAsync(Show, null, new("shared", 1, 2, ""), default);
        await catalog.DisconnectAsync();
        fixture.Ready.SetResult();
        await Assert.ThrowsAsync<StreamDiscoveryException>(() => episodes);
        await Assert.ThrowsAsync<StreamDiscoveryException>(() => options);
    }

    [Fact]
    public async Task DirectResumeResolvesPluginIdInParallelWithoutRequiringAnOpenDetailsView()
    {
        var fixture = new Provider();
        var catalog = new ProfileCatalog(new(fixture), fixture);
        await catalog.InstallAsync("one");
        using var plugins = new ProfilePlugins(fixture, fixture);
        await plugins.LoadAsync(default);
        var metadata = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sources = new StreamSources(catalog, plugins, TimeProvider.System, (_, ct) => metadata.Task.WaitAsync(ct));
        var episode = new Episode("video", 1, 2, "");

        using var cancel = new CancellationTokenSource();
        var stopped = sources.FindAsync(Show, null, episode, cancel.Token);
        Assert.False(stopped.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped);
        Assert.Empty(fixture.Queries);

        var pending = sources.FindAsync(Show, null, episode, default);
        Assert.False(pending.IsCompleted);
        metadata.SetResult(603);
        var results = await pending;
        Assert.Contains(results, result => result.Name == "one:video");
        Assert.Contains(results, result => result.Name == "Plugin");
        Assert.Equal(new ScriptQuery(603, "tv", 1, 2), Assert.Single(fixture.Queries));
    }

    [Fact]
    public async Task ThirteenthCompletedSearchEvictsOnlyTheOldestResult()
    {
        var fixture = new Provider();
        var catalog = new ProfileCatalog(new(fixture), fixture);
        using var plugins = new ProfilePlugins(fixture, fixture);
        await catalog.InstallAsync("one");
        var clock = new Clock();
        var sources = new StreamSources(catalog, plugins, clock);
        Task<IReadOnlyList<StreamOption>> Search(int i, bool refresh = false) =>
            sources.FindAsync(Show, null, new Episode($"video-{i}", 1, i, ""), default, refresh);
        for (int i = 0; i < 13; i++) await Search(i);
        await Search(1);
        await Search(12);
        Assert.Equal(13, fixture.Calls);
        await Search(0);
        Assert.Equal(14, fixture.Calls);
        await Search(0, true);
        Assert.Equal(15, fixture.Calls);
        clock.Now = TimeSpan.FromMinutes(1).Ticks;
        await Search(0);
        Assert.Equal(16, fixture.Calls);
        await catalog.DisconnectAsync();
        await catalog.InstallAsync("two");
        Assert.Equal("two:video-0", Assert.Single(await Search(0)).Name);
        Assert.Equal(17, fixture.Calls);
    }

    [Fact]
    public async Task CancellingOneSubscriberKeepsTheOtherSubscribersRequestAlive()
    {
        var fixture = new Provider();
        var catalog = new ProfileCatalog(new(fixture), fixture);
        using var plugins = new ProfilePlugins(fixture, fixture);
        await catalog.InstallAsync("pending");
        var sources = new StreamSources(catalog, plugins, TimeProvider.System);
        using var cancellation = new CancellationTokenSource();
        var first = sources.FindAsync(Show, null, null, cancellation.Token);
        var second = sources.FindAsync(Show, null, null, default);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        fixture.Ready.SetResult();
        Assert.Single(await second);
        Assert.Equal(1, fixture.Calls);
    }

    private sealed class Clock : TimeProvider
    {
        public long Now { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now;
    }

    private sealed class Provider : IStreamProvider, IProfileCatalogStore, IPluginRuntime, IProfileSnapshot<PluginRepository[]>
    {
        public readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public string ValidateProvider(string url) => url;
        public Task<IReadOnlyList<AddonCatalog>> CatalogsAsync(string manifest, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AddonCatalog>>([]);
        public async Task<IReadOnlyList<Episode>> EpisodesAsync(string manifest, string seriesId, CancellationToken ct)
        {
            if (manifest == "pending") await Ready.Task;
            return manifest switch
            {
                "stream-only" => throw new StreamDiscoveryException("No metadata."),
                "ambiguous" => [new("a", 1, 2, ""), new("b", 1, 2, "")],
                _ => [new(manifest + "-video", 1, 2, "")]
            };
        }
        public async Task<IReadOnlyList<StreamOption>> StreamsAsync(string manifest, string type, string videoId, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            if (manifest == "pending") await Ready.Task;
            return [new(manifest + ":" + videoId, "", manifest)];
        }
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => Task.CompletedTask;
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<LibraryTitle>> ReadCatalogAsync(string manifest, AddonCatalog row, CancellationToken ct) => throw new NotSupportedException();
        public Task<PluginRepository> ReadAsync(string url, CancellationToken ct) => throw new NotSupportedException();
        public void ValidateSettings(string json) => throw new NotSupportedException();
        public List<ScriptQuery> Queries { get; } = [];
        public Task<IReadOnlyList<StreamOption>> RunAsync(Scraper script, ScriptQuery query, CancellationToken ct)
        {
            Queries.Add(query);
            return Task.FromResult<IReadOnlyList<StreamOption>>([new("Plugin", "", "plugin-url")]);
        }
        public Task<PluginRepository[]?> LoadAsync(CancellationToken ct) =>
            Task.FromResult<PluginRepository[]?>([new("repo", "Demo", "1", [new("demo", "Demo", "", ["tv"], true)])]);
        public Task SaveAsync(PluginRepository[] state, CancellationToken ct) => throw new NotSupportedException();
    }
}
