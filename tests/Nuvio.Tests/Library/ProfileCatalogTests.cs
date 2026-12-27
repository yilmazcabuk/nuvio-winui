using System.Net;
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

    private sealed class Responses : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public bool Offline { get; set; }
        public string Manifest { get; set; } =
            """{"id":"demo","name":"Demo","catalogs":[{"type":"movie","id":"featured"}]}""";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            if (Offline) throw new HttpRequestException();
            var body = request.RequestUri!.AbsolutePath.EndsWith("/manifest.json", StringComparison.Ordinal)
                ? Manifest
                : """{"metas":[{"name":"Eclipse","id":"one","type":"movie"}]}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    public void Dispose() => temp.Delete(true);
}
