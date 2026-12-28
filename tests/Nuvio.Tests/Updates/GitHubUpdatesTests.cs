using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;
using Nuvio.Infrastructure.Updates;

namespace Nuvio.Tests.Updates;

public sealed class GitHubUpdatesTests : IDisposable
{
    private const string Repository = "yilmazcabuk/nuvio-winui";
    private const string Releases = $"https://api.github.com/repos/{Repository}/releases?per_page=100";
    private const string DirectoryUrl = $"https://github.com/{Repository}/releases/download/v0.1.46-beta/";
    private const string Msi = "Nuvio-Windows-x64-0.1.46-beta.msi";
    private const string Sums = DesktopUpdate.ManifestName;
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-update-");
    private readonly Routes routes = new();
    private readonly GitHubUpdates adapter;
    private readonly UpdateService service;
    private static readonly byte[] Package = Encoding.UTF8.GetBytes(new string('A', 512 * 1024));
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Package));
    private static readonly string Checksum = $"{Hash.ToLowerInvariant()}  {Msi}\n";

    public GitHubUpdatesTests()
    {
        adapter = new GitHubUpdates(root.FullName, handler: routes);
        service = new UpdateService(adapter, "0.1.45-beta");
        SetRelease();
    }

    public void Dispose()
    {
        adapter.Dispose();
        root.Delete(true);
    }

    private void SetRelease(string? checksum = null, string? origin = null, string? packageDigest = null,
        string? manifestDigest = null)
    {
        var manifest = Encoding.UTF8.GetBytes(checksum ?? Checksum);
        var assets = new[]
        {
            new { name = Msi, state = "uploaded", browser_download_url = (origin ?? DirectoryUrl) + Msi,
                size = Package.Length, digest = packageDigest },
            new { name = Sums, state = "uploaded", browser_download_url = DirectoryUrl + Sums,
                size = manifest.Length, digest = manifestDigest }
        };
        var release = new { tag_name = "v0.1.46-beta", name = "WinUI", body = "Release notes", draft = false,
            prerelease = true, assets };
        routes.Map[Releases] = () => Ok(JsonSerializer.SerializeToUtf8Bytes(new[] { release }));
        routes.Map[DirectoryUrl + Sums] = () => Ok(manifest);
        routes.Map[DirectoryUrl + Msi] = () => Ok(Package);
    }

    private async Task<DesktopUpdate> OfferAsync() =>
        Assert.IsType<DesktopUpdate>((await service.CheckAsync(UpdateChannel.AllReleases)).Available);

    [Fact]
    public async Task VerifiesBothPublishedDigestsBeforeHandingOffUnderAReadLock()
    {
        var checksum = $"# assets\r\n{Hash} *{Msi}\r\n";
        SetRelease(checksum, packageDigest: $"sha256:{Hash}", manifestDigest:
            $"sha256:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(checksum)))}");
        const string cdn = "https://release-assets.githubusercontent.com/assets/signed?token=example";
        routes.Map[cdn] = routes.Map[DirectoryUrl + Msi];
        routes.Map[DirectoryUrl + Msi] = () => Redirect(cdn);
        var offer = await OfferAsync();
        Assert.Equal("Release notes", offer.Notes);
        var progress = new Reports();
        using var verified = await service.DownloadAsync(offer, progress);
        var file = Assert.Single(root.GetFiles("*", SearchOption.AllDirectories));
        Assert.Equal(Msi, file.Name);
        Assert.Throws<IOException>(() => File.OpenWrite(file.FullName).Dispose());
        var installer = new Installer();
        await verified.InstallAsync(installer, _ => Task.CompletedTask);
        Assert.Equal(file.FullName, installer.Path);
        Assert.True(File.Exists(file.FullName));
        using var writableAgain = File.OpenWrite(file.FullName);
        Assert.Equal([Releases, DirectoryUrl + Sums, DirectoryUrl + Msi, cdn], routes.Visited);
        Assert.InRange(progress.Values.Count, 2, 100);
        Assert.Equal(progress.Values.Distinct().Order(), progress.Values);
        Assert.Equal(1, progress.Values.Last());
    }

    [Theory]
    [InlineData("http://github.com/yilmazcabuk/nuvio-winui/releases/download/v0.1.46-beta/")]
    [InlineData("https://github.com/NuvioMedia/NuvioDesktop/releases/download/v0.1.46-beta/")]
    [InlineData("https://github.com/yilmazcabuk/nuvio-winui/releases/download/v0.1.47-beta/")]
    public async Task NeverDownloadsAnAssetFromAnotherRelease(string origin)
    {
        SetRelease(origin: origin);
        Assert.Null((await service.CheckAsync(UpdateChannel.AllReleases)).Available);
        Assert.Equal([Releases], routes.Visited);
    }

    [Theory]
    [InlineData("other/repo/extra")]
    [InlineData("owner/repo?q=x")]
    [InlineData("owner/..")]
    [InlineData("https://example.invalid")]
    [InlineData("owner.invalid/repo")]
    [InlineData("-owner/repo")]
    [InlineData("owner/.invalid")]
    public void RepositoryMustBeTwoPathSegments(string repository)
    {
        Assert.Throws<ArgumentException>(() => new GitHubUpdates(root.FullName, repository));
    }

    [Theory]
    [InlineData("https://release-assets.githubusercontent.com.example.test/msi")]
    [InlineData("https://example.test@objects.githubusercontent.com/msi")]
    [InlineData("http://objects.githubusercontent.com/msi")]
    [InlineData("https://localhost/msi")]
    [InlineData("/relative/path")]
    public async Task RejectsUntrustedRedirectsBeforeFollowing(string redirect)
    {
        routes.Map[DirectoryUrl + Sums] = () => Redirect(redirect);
        await RefusedAsync(UpdateFailure.Download);
        Assert.Equal([Releases, DirectoryUrl + Sums], routes.Visited);
    }

    [Theory]
    [InlineData("[null]")]
    [InlineData("""[{"tag_name":"v0.1.46-beta","draft":false,"prerelease":false,"assets":[null]}]""")]
    [InlineData("""[{"draft":true,"draft":false}]""")]
    [InlineData("not json")]
    public async Task RejectsInvalidReleases(string body)
    {
        routes.Map[Releases] = () => Ok(Encoding.UTF8.GetBytes(body));
        var failure = await Assert.ThrowsAsync<UpdateException>(() => service.CheckAsync(UpdateChannel.AllReleases));
        Assert.Equal(UpdateFailure.Feed, failure.Reason);
    }

    [Fact]
    public async Task HttpFailureIsNotUpToDate()
    {
        routes.Map[Releases] = () => new(HttpStatusCode.NotFound);
        var failure = await Assert.ThrowsAsync<UpdateException>(() => service.CheckAsync(UpdateChannel.AllReleases));
        Assert.Equal(UpdateFailure.Feed, failure.Reason);
        Assert.Contains("private or unavailable", failure.Message);
    }

    [Fact]
    public async Task ConfiguredPublicMirrorOwnsMetadataManifestAndMsi()
    {
        const string mirror = "public-owner/windows-releases";
        static string Route(string path) => path.Replace(Repository, mirror, StringComparison.Ordinal);
        var handler = new Routes();
        SetRelease(origin: Route(DirectoryUrl));
        using var original = routes.Map[Releases]();
        var json = Route(await original.Content.ReadAsStringAsync());
        handler.Map[Route(Releases)] = () => Ok(Encoding.UTF8.GetBytes(json));
        handler.Map[Route(DirectoryUrl + Sums)] = routes.Map[DirectoryUrl + Sums];
        handler.Map[Route(DirectoryUrl + Msi)] = routes.Map[DirectoryUrl + Msi];
        using var source = new GitHubUpdates(root.FullName, mirror, handler);
        var client = new UpdateService(source, "0.1.45-beta");
        var offer = await client.CheckAsync(UpdateChannel.AllReleases);
        (await client.DownloadAsync(offer.Available!)).Dispose();
        Assert.Empty(root.GetFileSystemInfos());
        Assert.Equal([Route(Releases), Route(DirectoryUrl + Sums), Route(DirectoryUrl + Msi)], handler.Visited);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("wrong file")]
    [InlineData("wrong directory")]
    [InlineData("ambiguous")]
    [InlineData("case collision")]
    [InlineData("non hex")]
    [InlineData("different package digest")]
    [InlineData("different manifest digest")]
    public async Task InvalidManifestStopsBeforeMsiRequest(string failure)
    {
        switch (failure)
        {
            case "missing": routes.Map[DirectoryUrl + Sums] = () => new(HttpStatusCode.NotFound); break;
            case "wrong file": SetRelease($"{Hash}  another.msi\n"); break;
            case "wrong directory": SetRelease($"{Hash}  ../{Msi}\n"); break;
            case "ambiguous": SetRelease(Checksum + Checksum); break;
            case "case collision": SetRelease(Checksum + Checksum.ToUpperInvariant()); break;
            case "non hex": SetRelease("g" + Checksum[1..]); break;
            case "different package digest": SetRelease(packageDigest: $"sha256:{new string('0', 64)}"); break;
            case "different manifest digest": SetRelease(manifestDigest: $"sha256:{new string('0', 64)}"); break;
        }
        await RefusedAsync(failure == "missing" ? UpdateFailure.Download : UpdateFailure.Checksum);
        Assert.Equal([Releases, DirectoryUrl + Sums], routes.Visited);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task IncorrectOrTruncatedStreamingBodyIsDeleted(int sizeDifference)
    {
        routes.Map[DirectoryUrl + Msi] = () =>
        {
            var response = Ok(new byte[Package.Length + sizeDifference]);
            response.Content.Headers.ContentLength = null;
            return response;
        };
        await RefusedAsync(sizeDifference == 0 ? UpdateFailure.Checksum : UpdateFailure.Download);
        Assert.Contains(DirectoryUrl + Msi, routes.Visited);
    }

    [Fact]
    public async Task CancelDuringDownloadRemovesOnlyItsOwnStage()
    {
        var offer = await OfferAsync();
        using var first = await service.DownloadAsync(offer);
        var file = Assert.Single(root.GetFiles("*", SearchOption.AllDirectories));
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.DownloadAsync(offer, new Reports(cancellation.Cancel), cancellation.Token));
        Assert.Equal(file.FullName, Assert.Single(root.GetFiles("*", SearchOption.AllDirectories)).FullName);
        first.Dispose();
        Assert.Empty(root.GetFileSystemInfos());
    }

    [Fact]
    public async Task ReclaimsOnlyExpiredSingleInstallerStages()
    {
        var stale = Stage();
        var current = Stage(old: false);
        var unknown = Stage(name: "other.msi");
        var extra = Stage(extraFile: true);
        var other = Stage(directory: "release-user");
        (await service.DownloadAsync(await OfferAsync())).Dispose();
        Assert.False(Directory.Exists(stale));
        foreach (string path in new[] { current, unknown, extra, other }) Assert.True(Directory.Exists(path));

        string Stage(bool old = true, string name = Msi, bool extraFile = false, string? directory = null)
        {
            var stage = root.CreateSubdirectory(directory ?? $"release-{Guid.NewGuid():N}");
            var file = Path.Combine(stage.FullName, name);
            File.WriteAllText(file, "fixture");
            if (extraFile) File.WriteAllText(Path.Combine(stage.FullName, "important.txt"), "fixture");
            if (old)
            {
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-10));
                stage.LastWriteTimeUtc = DateTime.UtcNow.AddDays(-10);
            }
            return stage.FullName;
        }
    }

    private async Task RefusedAsync(UpdateFailure expected)
    {
        var offer = await OfferAsync();
        var error = await Assert.ThrowsAsync<UpdateException>(() => service.DownloadAsync(offer));
        Assert.Equal(expected, error.Reason);
        Assert.Empty(root.GetFileSystemInfos());
    }

    private static HttpResponseMessage Ok(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
    private static HttpResponseMessage Redirect(string target) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(target, UriKind.RelativeOrAbsolute) } };

    private sealed class Routes : HttpMessageHandler
    {
        public readonly Dictionary<string, Func<HttpResponseMessage>> Map = [];
        public readonly List<string> Visited = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Null(request.Headers.Authorization);
            var url = request.RequestUri!.AbsoluteUri;
            Visited.Add(url);
            return Task.FromResult(Map[url]());
        }
    }

    private sealed class Reports(Action? report = null) : IProgress<double>
    {
        public readonly List<double> Values = [];
        public void Report(double value)
        {
            Values.Add(value);
            report?.Invoke();
        }
    }

    private sealed class Installer : IUpdateInstaller
    {
        public string? Path { get; private set; }

        public Task VerifyAsync(string path, CancellationToken ct)
        {
            Assert.Throws<IOException>(() => File.OpenWrite(path).Dispose());
            return Task.CompletedTask;
        }

        public Task StartAsync(string path, CancellationToken ct)
        {
            Path = path;
            Assert.Equal(Package, File.ReadAllBytes(path));
            Assert.Throws<IOException>(() => File.OpenWrite(path).Dispose());
            return Task.CompletedTask;
        }
    }
}
