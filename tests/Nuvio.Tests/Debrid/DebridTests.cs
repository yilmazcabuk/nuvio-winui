using System.Text.Json;
using Nuvio.Application.Cloud;
using Nuvio.Domain.Cloud;
using Nuvio.Domain.Debrid;
using Nuvio.Tests.Cloud;

namespace Nuvio.Tests.Debrid;

public sealed class DebridTests
{
    private const string Hash = "0123456789abcdef0123456789abcdef01234567";
    private const string Magnet = "magnet:?xt=urn:btih:" + Hash + "&tr=https://tracker.invalid/private&dn=private";
    private const string Torbox = """{"success":true,"data":{}}""";
    private const string Premiumize = """{"status":"success"}""";

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Progress(Action<DeviceCode> display) : IProgress<DeviceCode>
    {
        public void Report(DeviceCode value) => display(value);
    }

    [Fact]
    public async Task LibraryAndResolverPermissionsAreIndependentAcrossRestarts()
    {
        using var host = new FixtureCloud();
        host.Reply = uri => uri.AbsolutePath switch
        {
            "/api/account/info" => Premiumize,
            "/api/item/listall" => """{"status":"success","files":[{"id":"7","name":"Sample.mp4"}]}""",
            "/api/cache/check" => """{"status":"success","response":[true]}""",
            _ => Torbox
        };
        using (var library = host.Open())
        {
            var first = await library.ConnectAsync(CloudProvider.Premiumize, "first");
            Assert.True(first.LibraryEnabled);
            Assert.False(first.ResolvingEnabled);
            await Assert.ThrowsAsync<CloudException>(() => library.IsCachedAsync(Hash));
            var old = Assert.Single((await library.RefreshAsync()).Files);
            var configured = await library.ConfigureAsync(false, true);
            Assert.Empty(configured.Files);
            await Assert.ThrowsAsync<CloudException>(() => library.PlaybackAsync(old));
            await Assert.ThrowsAsync<CloudException>(() => library.RefreshAsync());
            Assert.Equal(2, host.Requests.Count);
        }
        using var restored = host.Open();
        Assert.True(await restored.IsCachedAsync(Hash));
        var linked = await restored.ConnectAsync(CloudProvider.Torbox, "second");
        Assert.Equal(2, linked.Accounts.Count);
        Assert.False(linked.LibraryEnabled);
        Assert.True(linked.ResolvingEnabled);
        var remaining = await restored.DisconnectAsync(CloudProvider.Premiumize);
        Assert.Equal(CloudProvider.Torbox, Assert.Single(remaining.Accounts));
        var cleared = await restored.DisconnectAsync();
        Assert.False(cleared.LibraryEnabled);
        Assert.False(cleared.ResolvingEnabled);
    }

    [Fact]
    public async Task CacheHitRequiresExplicitOpenAndNeverForwardsPrivateTrackerQueries()
    {
        using var host = new FixtureCloud();
        using var library = host.Open();
        host.Reply = uri => uri.AbsolutePath switch
        {
            "/v1/api/user/me" => Torbox,
            "/v1/api/torrents/checkcached" => JsonSerializer.Serialize(new
            { success = true, data = new Dictionary<string, object> { [Hash] = new { name = "Sample" } } }),
            "/v1/api/torrents/createtorrent" => """{"data":{"torrent_id":8}}""",
            "/v1/api/torrents/mylist" => """{"data":{"files":[{"id":9,"short_name":"Sample.mp4"}]}}""",
            "/v1/api/torrents/requestdl" => """{"data":"https://cdn.invalid/video"}""",
            _ => throw new InvalidOperationException()
        };
        await library.ConnectAsync(CloudProvider.Torbox, "sample");
        await library.ConfigureAsync(true, true);
        Assert.True(await library.IsCachedAsync(Magnet));
        Assert.True(await library.IsCachedAsync(Hash.ToUpperInvariant()));
        Assert.Equal(2, host.Requests.Count);
        var file = Assert.Single(await library.OpenCachedAsync(Magnet));
        var request = await library.PlaybackAsync(file);
        Assert.Equal("Sample.mp4", request.Session.Title);
        var create = Assert.Single(host.Requests, r => r.Uri.AbsolutePath.EndsWith("createtorrent"));
        Assert.Contains("add_only_if_cached", create.Body);
        Assert.Contains("magnet:?xt=urn:btih:" + Hash, create.Body);
        Assert.DoesNotContain(host.Requests, r => r.Body?.Contains("private") == true);
        Assert.Contains(host.Requests, r => r.Uri.Query == "?id=8&bypass_cache=true");
        await library.DisconnectAsync();
        await library.ConnectAsync(CloudProvider.Torbox, "sample");
        await Assert.ThrowsAsync<CloudException>(() => library.PlaybackAsync(file));
    }

    [Fact]
    public async Task PremiumizeOnlyOpensCachedVideosAndRenewsTheSignedLink()
    {
        using var host = new FixtureCloud();
        var clock = new Clock();
        using var library = host.Open(clock: clock);
        int checks = 0, links = 0;
        host.Reply = uri => uri.AbsolutePath switch
        {
            "/api/account/info" => Premiumize,
            "/api/cache/check" => JsonSerializer.Serialize(new { status = "success", response = new[] { ++checks > 1 } }),
            "/api/transfer/directdl" => JsonSerializer.Serialize(new
            {
                status = "success",
                content = new[]
            {
                new { path = "Sample.txt", link = "https://cdn.invalid/text" },
                new { path = "Video/Feature.mkv", link = "https://cdn.invalid/video?key=" + ++links }
            }
            }),
            _ => throw new InvalidOperationException()
        };
        await library.ConnectAsync(CloudProvider.Premiumize, "first");
        await library.ConfigureAsync(true, true);
        Assert.False(await library.IsCachedAsync(Hash));
        await Assert.ThrowsAsync<CloudException>(() => library.OpenCachedAsync(Hash));
        Assert.Equal(1, checks);
        Assert.Equal(0, links);
        clock.Now = clock.Now.AddSeconds(16);
        var file = Assert.Single(await library.OpenCachedAsync(Magnet));
        Assert.Equal("Feature.mkv", file.Name);
        Assert.Equal((await library.PlaybackAsync(file)).Session, (await library.PlaybackAsync(file)).Session);
        Assert.Equal(3, links);
        Assert.Equal(2, checks);
        Assert.Contains(host.Requests, item => item.Body == "items%5B%5D=" + Hash);
        Assert.DoesNotContain(host.Requests, r => r.Body?.Contains("private") == true);
        clock.Now = clock.Now.AddSeconds(91);
        Assert.True(await library.IsCachedAsync(Hash));
        await library.ConnectAsync(CloudProvider.Premiumize, "different");
        Assert.True(await library.IsCachedAsync(Hash));
        Assert.Equal(4, checks);
        Assert.Empty((await library.OpenAsync()).Files);
    }

    [Theory]
    [InlineData("magnet:?xt=urn:btih:1234")]
    [InlineData("magnet:?dn=private")]
    [InlineData("https://provider.invalid/file.torrent")]
    [InlineData("0123456789abcdef0123456789abcdef0123456z")]
    public void MalformedTopicsAreRejected(string source) => Assert.Null(CachedVideo.Hash(source));

    [Theory]
    [InlineData(CloudProvider.Torbox)]
    [InlineData(CloudProvider.Premiumize)]
    public async Task DeviceTokenIsExchangedThenValidatedBeforeSaving(CloudProvider provider)
    {
        using var host = new FixtureCloud();
        using var library = host.Open();
        int polls = 0;
        var torbox = provider == CloudProvider.Torbox;
        host.Reply = uri => uri.AbsolutePath switch
        {
            "/v1/api/user/me" => Torbox,
            "/api/account/info" => Premiumize,
            "/v1/api/user/auth/device/start" =>
                """{"data":{"device_code":"private","code":"CODE","verification_url":"https://torbox.app/device","interval":1}}""",
            "/v1/api/user/auth/device/token" => polls++ == 0 ? """{"success":false,"detail":"Device code pending"}"""
                : """{"data":{"access_token":"redeemed"}}""",
            "/token" => polls++ == 0 ?
                """{"device_code":"private","user_code":"CODE","verification_uri":"https://www.premiumize.me/device","interval":1}"""
                : """{"access_token":"redeemed"}""",
            _ => throw new InvalidOperationException()
        };
        DeviceCode? screen = null;
        var result = await library.AuthorizeAsync(provider, "app", new Progress(value => screen = value));
        Assert.True(result.Connected);
        Assert.Equal("CODE", screen?.UserCode);
        Assert.DoesNotContain("private", screen?.VerificationUrl);
        Assert.Equal("redeemed", host.Requests.Last().Key);
        var exchange = host.Requests.ToArray()[^2];
        Assert.Null(exchange.Key);
        Assert.Contains(torbox ? "\"device_code\":\"private\"" : "code=private", exchange.Body);
    }

    [Fact]
    public async Task ExpiredForeignAndCancelledDeviceCodesCannotConnect()
    {
        using var host = new FixtureCloud();
        using var library = host.Open();
        using var cts = new CancellationTokenSource();
        var display = new Progress(_ => cts.Cancel());
        const string client = "app";
        const CloudProvider provider = CloudProvider.Premiumize;
        host.Reply = _ => """
            {"device_code":"key","user_code":"code","verification_uri":"https://premiumize.me.attacker.invalid/"}
            """;
        await Assert.ThrowsAsync<CloudException>(() => library.AuthorizeAsync(provider, client, display));
        host.Reply = _ => """
            {"device_code":"key","user_code":"code","verification_uri":"https://premiumize.me/device","expires_in":0}
            """;
        await Assert.ThrowsAsync<CloudException>(() => library.AuthorizeAsync(provider, client, display));
        Assert.False(cts.IsCancellationRequested);
        host.Reply = _ => """
            {"device_code":"key","user_code":"code","verification_uri":"https://premiumize.me/device","interval":15}
            """;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            library.AuthorizeAsync(provider, client, display, cts.Token));
        Assert.Equal(3, host.Requests.Count);
        Assert.False((await library.OpenAsync()).Connected);
        Assert.Empty(host.Directory.GetFiles());
    }
}
