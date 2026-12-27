using Nuvio.Application.Library;
using Nuvio.Application.Plugins;
using Nuvio.Application.Profiles;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Streams;

public sealed class StreamSourcesTests
{
    private static readonly LibraryTitle Show = new("show", "series", "Series");

    [Fact]
    public async Task ResolvesProviderLocalIdsAndSkipsAmbiguousOrDisabledSources()
    {
        var fixture = new Provider();
        var catalog = new ProfileCatalog(new(fixture), fixture);
        using var plugins = new ProfilePlugins(fixture, fixture);
        foreach (var name in new[] { "one", "two", "ambiguous", "stream-only", "off" })
            await catalog.InstallAsync(name);
        await catalog.SetEnabledAsync(catalog.Installed[0], false);
        var sources = new StreamSources(catalog, plugins);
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
        var sources = new StreamSources(catalog, plugins);
        var episodes = sources.EpisodesAsync(Show, default);
        var options = sources.FindAsync(Show, null, new("shared", 1, 2, ""), default);
        await catalog.DisconnectAsync();
        fixture.Ready.SetResult();
        await Assert.ThrowsAsync<StreamDiscoveryException>(() => episodes);
        await Assert.ThrowsAsync<StreamDiscoveryException>(() => options);
    }

    private sealed class Provider : IStreamProvider, IProfileCatalogStore, IPluginRuntime, IProfileSnapshot<PluginRepository[]>
    {
        public readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
            if (manifest == "pending") await Ready.Task;
            return [new(manifest + ":" + videoId, "", manifest)];
        }
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => Task.CompletedTask;
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<LibraryTitle>> ReadCatalogAsync(string manifest, AddonCatalog row, CancellationToken ct) => throw new NotSupportedException();
        public Task<PluginRepository> ReadAsync(string url, CancellationToken ct) => throw new NotSupportedException();
        public void ValidateSettings(string json) => throw new NotSupportedException();
        public Task<IReadOnlyList<StreamOption>> RunAsync(Scraper script, ScriptQuery query, CancellationToken ct) => throw new NotSupportedException();
        public Task<PluginRepository[]?> LoadAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task SaveAsync(PluginRepository[] state, CancellationToken ct) => throw new NotSupportedException();
    }
}
