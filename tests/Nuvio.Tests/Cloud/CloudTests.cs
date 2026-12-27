using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Nuvio.Application.Cloud;
using Nuvio.Domain.Cloud;
using Nuvio.Infrastructure.Cloud;

namespace Nuvio.Tests.Cloud;

internal sealed class FixtureCloud : IDisposable
{
    internal readonly DirectoryInfo Directory = System.IO.Directory.CreateTempSubdirectory();
    internal readonly ConcurrentQueue<(Uri Uri, string? Key, string? Body)> Requests = new();
    internal Func<Uri, string> Reply { get; set; } = _ => throw new InvalidOperationException();

    private sealed class Handler(FixtureCloud fixture) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            fixture.Requests.Enqueue((uri, request.Headers.Authorization?.Parameter,
                request.Content == null ? null : await request.Content.ReadAsStringAsync(ct)));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(fixture.Reply(uri)) };
        }
    }

    internal CloudLibrary Open(int slot = 1, TimeProvider? clock = null) => CloudServices.Create(Directory.FullName, slot,
        raw => Encoding.ASCII.GetBytes(Convert.ToBase64String(raw)),
        encoded => Convert.FromBase64String(Encoding.ASCII.GetString(encoded)), new Handler(this), clock);

    public void Dispose() => Directory.Delete(true);
}

public sealed class CloudTests
{
    private const string Torbox = """{"success":true,"data":{}}""";
    private const string Premiumize = """{"status":"success"}""";
    private const string Files = """
        {"status":"success","files":[{"id":"42/?","path":"/Series/Preview.webm","size":300},
          {"id":"43","name":"Artwork.png"},{"id":"44","name":"Sample","mime_type":"video/mp4"}]}
        """;

    [Fact]
    public async Task ReopenKeepsTheSelectedFileButAlwaysRequestsANewLink()
    {
        using var host = new FixtureCloud();
        int generation = 0;
        host.Reply = uri => uri.AbsolutePath switch
        {
            "/api/account/info" => Premiumize,
            "/api/item/listall" => Files,
            "/api/item/details" => JsonSerializer.Serialize(new
            { status = "success", link = "https://cdn.invalid/video.mp4?secret=" + ++generation }),
            _ => throw new InvalidOperationException()
        };
        string identity;
        using (var first = host.Open())
        {
            await first.ConnectAsync(CloudProvider.Premiumize, "private-key");
            var result = await first.RefreshAsync();
            Assert.Equal(2, result.Files.Count);
            var selected = Assert.Single(result.Files, file => file.Collection == "Series");
            var request = await first.PlaybackAsync(selected);
            Assert.Equal("Preview.webm", request.Session.Title);
            Assert.False(request.Session.IsCatalog);
            identity = request.Session.VideoId;
            Assert.DoesNotContain("secret", identity);
        }
        var disk = await File.ReadAllTextAsync(Path.Combine(host.Directory.FullName, "cloud-1.bin"));
        Assert.DoesNotContain("private-key", disk);
        Assert.DoesNotContain("secret", Encoding.UTF8.GetString(Convert.FromBase64String(disk)));

        using var second = host.Open();
        var reopened = await second.OpenAsync();
        var file = Assert.Single(reopened.Files, item => item.StableKey == reopened.Selected);
        Assert.Equal(identity, (await second.PlaybackAsync(file)).Session.VideoId);
        Assert.Equal(2, generation);
        Assert.All(host.Requests, request =>
        {
            Assert.Equal("www.premiumize.me", request.Uri.Host);
            Assert.Equal("private-key", request.Key);
        });
        Assert.Equal("?id=42%2F%3F", host.Requests.Last().Uri.Query);

        using var other = host.Open(2);
        Assert.False((await other.OpenAsync()).Connected);
        await second.DisconnectAsync();
        using var third = host.Open();
        Assert.False((await third.OpenAsync()).Connected);
        Assert.DoesNotContain("private-key", Encoding.UTF8.GetString(Convert.FromBase64String(
            File.ReadAllText(Path.Combine(host.Directory.FullName, "cloud-1.bin")))));
    }

    [Fact]
    public async Task TorboxPagesDeduplicateWithoutCollapsingSeparateKinds()
    {
        using var host = new FixtureCloud();
        using var library = host.Open();
        var first = Enumerable.Range(1, 100).Select(id => new
        {
            id,
            name = "Folder",
            files = new[] { new { id = 9, name = "Folder/Video.mkv" }, new { id = 10, name = "Sample.txt" } }
        }).ToArray();
        host.Reply = uri => uri.AbsolutePath switch
        {
            "/v1/api/user/me" => Torbox,
            var path when path.EndsWith("/mylist") => JsonSerializer.Serialize(new
            { data = uri.Query.Contains("offset=100") ? first[..1] : first }),
            var path when path.EndsWith("/requestdl") => """{"success":true,"data":"https://cdn.invalid/video"}""",
            _ => throw new InvalidOperationException()
        };
        await library.ConnectAsync(CloudProvider.Torbox, "key+opaque");
        var result = await library.RefreshAsync();
        Assert.Equal(300, result.Files.Select(file => file.StableKey).Distinct().Count());
        Assert.Equal(6, host.Requests.Count(item => item.Uri.AbsolutePath.EndsWith("/mylist")));
        foreach (var file in result.Files.Where(f => f.ItemId == "1")) await library.PlaybackAsync(file);
        foreach (var key in new[] { "torrent_id", "usenet_id", "web_id" })
            Assert.Contains(host.Requests, item => item.Uri.Query == $"?token=key%2Bopaque&{key}=1&file_id=9&zip_link=false");
    }

    [Fact]
    public async Task SwitchingAccountsRejectsStaleFilesAndConcurrentWriters()
    {
        using var host = new FixtureCloud();
        using var first = host.Open();
        using var second = host.Open();
        host.Reply = uri => uri.AbsolutePath switch
        {
            "/api/account/info" => Premiumize,
            "/api/item/listall" => Files,
            _ => Torbox
        };
        await first.ConnectAsync(CloudProvider.Premiumize, "first");
        var oldFile = (await first.RefreshAsync()).Files[0];
        await second.OpenAsync();
        await first.ConnectAsync(CloudProvider.Torbox, "other");
        await Assert.ThrowsAsync<CloudException>(() => first.PlaybackAsync(oldFile));
        Assert.Equal(2, (await first.SelectAsync(CloudProvider.Premiumize)).Files.Count);
        await first.ConnectAsync(CloudProvider.Premiumize, "replacement");
        await Assert.ThrowsAsync<CloudException>(() => first.PlaybackAsync(oldFile));
        await Assert.ThrowsAsync<CloudException>(() => second.DisconnectAsync());
        var current = await first.DisconnectAsync();
        Assert.Equal(CloudProvider.Torbox, current.Provider);
        Assert.True(current.Connected);
    }

    [Theory]
    [InlineData("http://127.0.0.1/private")]
    [InlineData("https://private@cdn.invalid/video")]
    [InlineData("file:///private")]
    [InlineData("https://cdn.invalid/private.torrent")]
    public async Task UnsafeLinkAndProviderFailuresNeverRevealSignedRequests(string link)
    {
        using var host = new FixtureCloud();
        using var cloud = host.Open();
        host.Reply = uri => uri.AbsolutePath switch
        {
            "/api/account/info" => Premiumize,
            "/api/item/listall" => Files,
            _ => JsonSerializer.Serialize(new { status = "success", link })
        };
        await cloud.ConnectAsync(CloudProvider.Premiumize, "fixture-private");
        var file = (await cloud.RefreshAsync()).Files.First();
        var invalid = await Assert.ThrowsAsync<CloudException>(() => cloud.PlaybackAsync(file));
        Assert.DoesNotContain("private", invalid.ToString());
        host.Reply = _ => throw new HttpRequestException("fixture-private");
        var network = await Assert.ThrowsAsync<CloudException>(() => cloud.RefreshAsync());
        Assert.DoesNotContain("private", network.ToString());
        Assert.Equal(2, (await cloud.OpenAsync()).Files.Count);
    }
}
