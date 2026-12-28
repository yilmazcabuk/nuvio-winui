using System.Net;
using Nuvio.Application.Plugins;
using Nuvio.Application.Profiles;
using Nuvio.Application.Streams;
using Nuvio.Domain.Streams;
using Nuvio.Infrastructure.Plugins;
using Nuvio.Infrastructure.Storage;
using Nuvio.Windows.Accounts;

namespace Nuvio.Tests.Scrapers;

public sealed class PluginTests
{
    private const string Address = "https://plugin.test/private/manifest.json";
    private static Scraper Script(string code) => new("movies", "Movies", code, ["movie"], true);

    [Fact]
    public async Task RemovingAConfiguredRepositoryRequiresTheOriginalSelectionAndASuccessfulWrite()
    {
        var first = new PluginRepository(Address, "Movies", "1", [Script("")]);
        var selected = first with { Address = "https://plugin.test/second/manifest.json",
            Scripts = [Script("") with { Settings = """{"name":"Private"}""" }] };
        var store = new Snapshot([first, selected]);
        using var plugins = new ProfilePlugins(store, new Deferred());
        await plugins.LoadAsync(default);
        await Assert.ThrowsAsync<StreamDiscoveryException>(() => plugins.RemoveAsync(selected with { }, default));
        await Assert.ThrowsAsync<IOException>(() => plugins.RemoveAsync(selected, default));
        Assert.Equal(new[] { first, selected }, plugins.Repositories);
        store.Fail = false;
        using var restored = new ProfilePlugins(store, new Deferred());
        await restored.LoadAsync(default);
        Assert.Equal(selected.Scripts[0].Settings, restored.Repositories[1].Scripts[0].Settings);
        await restored.RemoveAsync(restored.Repositories[1], default);
        Assert.Same(first, Assert.Single((await store.LoadAsync(default))!));
    }

    private sealed class Snapshot(PluginRepository[] saved) : IProfileSnapshot<PluginRepository[]>
    {
        internal bool Fail { get; set; } = true;
        public Task<PluginRepository[]?> LoadAsync(CancellationToken ct) => Task.FromResult<PluginRepository[]?>(saved);
        public Task SaveAsync(PluginRepository[] state, CancellationToken ct)
        {
            if (Fail) throw new IOException();
            saved = state;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task DesktopExportAwaitsInIndependentInterpreters()
    {
        using var http = new HttpClient(new DualFetch());
        var runtime = new ScriptRuntime(http);
        var script = Script("""
            module.exports.getStreams = async function(tmdbId, mediaType) {
                await Promise.resolve();
                const response = await fetch("https://example.test/" + tmdbId);
                return response.ok ? [{ title:"Desktop stream " + tmdbId + " " + mediaType,
                    url:"https://example.test/" + tmdbId + ".mp4", quality:"1080p", provider:"Desktop Test" }] : [];
            }
            """);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var results = await Task.WhenAll(Enumerable.Range(0, 32).Select(i =>
            runtime.RunAsync(script, new(i, "movie"), timeout.Token)));
        for (int i = 0; i < results.Length; i++)
        {
            var option = Assert.Single(results[i]);
            Assert.Equal($"Desktop stream {i} movie", option.Name);
            Assert.Equal($"https://example.test/{i}.mp4", option.Url);
            Assert.Contains("1080p", option.Description);
        }
    }

    [Fact]
    public async Task RepositorySettingsSurviveRestartAndRemovalDiscardsLateResponses()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var http = new HttpClient(new Repo());
            var store = new ProtectedProfileSnapshot<PluginRepository[]>(folder.FullName, "plugins",
                DpapiProtector.Protect, DpapiProtector.Unprotect);
            using var plugins = new ProfilePlugins(store, new ScriptRuntime(http));
            await plugins.InstallAsync(Address, default);
            var script = plugins.Repositories.Single().Scripts.Single();
            await plugins.ConfigureAsync(script, true, """{"name":"Private"}""", default);
            using var restored = new ProfilePlugins(store, new ScriptRuntime(http));
            await restored.LoadAsync(default);
            Assert.Equal("Private", Assert.Single(await restored.StreamsAsync(new(603, "movie"), default)).Name);
            var late = new Deferred();
            using var removing = new ProfilePlugins(store, late);
            await removing.LoadAsync(default);
            using var cancelled = new CancellationTokenSource();
            var obsolete = removing.StreamsAsync(new(1, "movie"), cancelled.Token);
            var another = removing.StreamsAsync(new(2, "movie"), default);
            cancelled.Cancel();
            await removing.RemoveAsync(removing.Repositories.Single(), default);
            late.Streams.SetResult([new("Late", "", "https://example.test")]);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => obsolete);
            Assert.Empty(await another);
            Assert.Empty((await store.LoadAsync(default))!);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task RefreshCannotReinstallARepositoryRemovedWhileManifestWasInFlight()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var store = new ProtectedProfileSnapshot<PluginRepository[]>(folder.FullName, "plugins",
                DpapiProtector.Protect, DpapiProtector.Unprotect);
            var original = new PluginRepository(Address, "Catalog", "1", [Script("")]);
            await store.SaveAsync([original], default);
            var runtime = new Deferred();
            using var plugins = new ProfilePlugins(store, runtime);
            await plugins.LoadAsync(default);
            var refresh = plugins.InstallAsync(Address, default);
            await plugins.RemoveAsync(Assert.Single(plugins.Repositories), default);
            runtime.Manifest.SetResult(original with { Version = "2" });
            await Assert.ThrowsAsync<StreamDiscoveryException>(() => refresh);
            Assert.Empty(plugins.Repositories);
            Assert.Empty((await store.LoadAsync(default))!);
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData("while(true){}")]
    [InlineData("module.exports.getStreams = () => System.IO.File.ReadAllText('secret')")]
    [InlineData("throw Error('https://secret.test/token')")]
    public async Task FailingScriptsStayBoundedWithoutExposingExceptions(string code)
    {
        using var http = new HttpClient(new Repo());
        var runtime = new ScriptRuntime(http);
        var error = await Assert.ThrowsAsync<StreamDiscoveryException>(() => runtime.RunAsync(Script(code), new(1, "movie"), default));
        Assert.DoesNotContain("secret", error.ToString());
    }

    private sealed class DualFetch : HttpMessageHandler
    {
        private int started;
        private readonly TaskCompletionSource pair = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Interlocked.Increment(ref started) == 2) pair.SetResult();
            await pair.Task.WaitAsync(ct);
            return new(HttpStatusCode.OK);
        }
    }

    private sealed class Repo : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.RequestUri!.AbsoluteUri == Address ?
                """{"name":"Catalog","version":"1","scrapers":[{"id":"test","name":"Example","filename":"entry.js"}]}""" :
                """module.exports.getStreams = async () => [{title:SCRAPER_SETTINGS.name,url:"https://example.test/movie.mp4"}]""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private sealed class Deferred : IPluginRuntime
    {
        public readonly TaskCompletionSource<IReadOnlyList<StreamOption>> Streams = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IReadOnlyList<StreamOption>> RunAsync(Scraper script, ScriptQuery query, CancellationToken ct) => Streams.Task;
        public readonly TaskCompletionSource<PluginRepository> Manifest = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<PluginRepository> ReadAsync(string url, CancellationToken ct) => Manifest.Task;
        public void ValidateSettings(string json) => throw new NotSupportedException();
    }
}
