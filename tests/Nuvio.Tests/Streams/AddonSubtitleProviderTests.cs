using System.Net;
using System.Text.Json;
using Nuvio.Application.Streams;
using Nuvio.Domain.Streams;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Tests.Streams;

public sealed class AddonSubtitleProviderTests
{
    private const string Manifest = "https://addon.test/config/manifest.json?key=abc%7Cdef";
    private const string Match = """{"subtitles":[{"url":"https://cdn.test/en.srt","lang":"eng"}]}""";

    [Fact]
    public async Task ExplicitStreamHintsMatchAnEpisodeWithoutSharingThePlaybackUrl()
    {
        using var provider = new AddonStreamProvider(new Handler(uri =>
        {
            if (uri.Host == "streams.test")
                return Json("""
                    {"streams":[{"url":"https://video.test/token.mp4?key=private","behaviorHints":{
                        "filename":"Episode [1] & 2.mkv","videoHash":"0123456789abCDef","videoSize":"4294967296"}}]}
                    """);
            Assert.Equal("https://addon.test/config/subtitles/series/tt123%3A1%3A2/" +
                "videoHash=0123456789abCDef&videoSize=4294967296&filename=Episode%20%5B1%5D%20%26%202.mkv.json?key=abc%7Cdef",
                uri.AbsoluteUri);
            return Json(Match);
        }));
        var stream = Assert.Single(await provider.StreamsAsync("https://streams.test", "series", "tt123:1:2", default));
        var subtitle = Assert.Single(await provider.SubtitlesAsync(Manifest, new("tv", "tt123:1:2", stream), default));
        Assert.Equal("en", subtitle.Language);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(@"C:\Private\Movie.mp4")]
    [InlineData("/private/movie.mkv")]
    [InlineData("movie.mp4?key=token.mp4")]
    [InlineData("https://video.test/private.mp4")]
    [InlineData("private%2Fmovie.mp4")]
    [InlineData("private\r\nmovie.mp4")]
    [InlineData("private")]
    public async Task MalformedHintsAndPlaybackLocationsAreNeverForwarded(string? filename)
    {
        var stream = new StreamOption("Name", "Description", "https://video.test/private.mp4?token=secret")
        {
            Filename = filename, VideoSize = -1, VideoHash = "hash&key=private"
        };
        using var provider = new AddonStreamProvider(new Handler(uri =>
        {
            Assert.Equal("https://addon.test/config/subtitles/movie/id%3Aa%2Fb.json?key=abc%7Cdef", uri.AbsoluteUri);
            return Json(Match);
        }));
        Assert.Single(await provider.SubtitlesAsync(Manifest, new("movie", "id:a/b", stream), default));
    }

    [Theory]
    [InlineData(404)]
    [InlineData(400)]
    [InlineData(200)]
    public async Task ProvidersWithoutAReleaseMatchCanStillReturnById(int status)
    {
        var paths = new List<string>();
        using var provider = new AddonStreamProvider(new Handler(uri =>
        {
            paths.Add(uri.AbsolutePath);
            if (paths.Count > 1) return Json(Match);
            return status == 200 ? Json("""{"subtitles":[]}""") : new((HttpStatusCode)status);
        }));
        var stream = new StreamOption("", "", "https://video.test/media") { VideoSize = 42 };
        Assert.Single(await provider.SubtitlesAsync(Manifest, new("movie", "tt1", stream), default));
        Assert.Equal(["/config/subtitles/movie/tt1/videoSize=42.json", "/config/subtitles/movie/tt1.json"], paths);
    }

    [Theory]
    [InlineData(307)]
    [InlineData(401)]
    [InlineData(429)]
    [InlineData(503)]
    public async Task OtherFailuresDoNotRetryOrExposeConfiguration(int status)
    {
        var calls = 0;
        using var provider = new AddonStreamProvider(new Handler(_ =>
        {
            calls++;
            return new((HttpStatusCode)status) { Headers = { Location = new Uri("https://elsewhere.test/") } };
        }));
        var stream = new StreamOption("", "", "https://video.test/media") { VideoSize = 42 };
        var error = await Assert.ThrowsAsync<StreamDiscoveryException>(() =>
            provider.SubtitlesAsync(Manifest, new("movie", "tt1", stream), default));
        Assert.Equal(1, calls);
        Assert.DoesNotContain("key=", error.ToString());
    }

    [Fact]
    public async Task CancellationStopsTheFallbackRequest()
    {
        using var stop = new CancellationTokenSource();
        var calls = 0;
        using var provider = new AddonStreamProvider(new Handler(_ =>
        {
            calls++;
            stop.Cancel();
            return new(HttpStatusCode.NotFound);
        }));
        var stream = new StreamOption("", "", "https://video.test/media") { VideoSize = 42 };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.SubtitlesAsync(Manifest, new("movie", "tt1", stream), stop.Token));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData("""{"error":"private configuration","subtitles":[]}""")]
    [InlineData("""{"subtitles":"private"}""")]
    public async Task InvalidResponsesAreFailuresAndNeverExposeThePayload(string body)
    {
        using var provider = new AddonStreamProvider(new Handler(_ => Json(body)));
        var error = await Assert.ThrowsAsync<StreamDiscoveryException>(() =>
            provider.SubtitlesAsync(Manifest, new("movie", "tt1"), default));
        Assert.DoesNotContain("private", error.ToString());
    }

    [Fact]
    public async Task SubtitleRowsAcceptLanguageAliasesAndDiscardDuplicatesAndUnsafeUrls()
    {
        using var provider = new AddonStreamProvider(new Handler(_ => Json("""
            {"subtitles":[null,{},{"url":"file:///local.srt"},{"url":"http://insecure.test/sub.srt"},
                {"url":"https://user:secret@cdn.test/file.srt"},{"url":"https://cdn.test/x","headers":{"key":"aaa"}},
                {"url":"https://cdn.test/1","language":"tur","label":" Turkish SDH "},
                {"url":"https://cdn.test/1","lang":"duplicate"},
                {"url":"https://cdn.test/2","lang":42,"languageCode":"eng","name":"Full"},
                {"url":"https://cdn.test/3","locale":"fr_FR"},{"url":"https://cdn.test/4","label":"German"},
                {"url":"https://cdn.test/5","label":"https://private.test/key"}]}
            """)));
        var items = await provider.SubtitlesAsync(Manifest, new("movie", "tt1"), default);
        Assert.Equal(["tr", "en", "fr", "de", "und"], items.Select(item => item.Language));
        Assert.Equal("Turkish SDH", items[0].Label);
        Assert.Equal("Full", items[1].Label);
        Assert.Null(items[^1].Label);
    }

    [Fact]
    public async Task OpenSubtitlesReleasesAreIdentifiableWithoutDisplayingPaths()
    {
        using var provider = new AddonStreamProvider(new Handler(_ => Json("""
            {"subtitles":[
                {"id":"123","lang":"eng","url":"https://cdn.test/1","movieReleaseName":"Series.S01E01.HD",
                 "subtitleFileName":"unused.srt"},
                {"id":"124","lang":"eng","url":"https://cdn.test/2","subtitleFileName":"C:\\Private\\Series.S01E01.SDH.srt"},
                {"id":"125","lang":"eng","url":"https://cdn.test/3","movieReleaseName":"/private/Series.S01E01.BluRay"},
                {"id":"126","lang":"eng","url":"https://cdn.test/4","subtitleFileName":"captions?key=private"}]}
            """)));
        var items = await provider.SubtitlesAsync(Manifest, new("series", "tt0795176:1:1"), default);
        Assert.Equal(["Series.S01E01.HD", "Series.S01E01.SDH.srt", "Series.S01E01.BluRay", null],
            items.Select(item => item.Label));
    }

    [Fact]
    public async Task LargeSubtitleResponsesAreBounded()
    {
        var payload = JsonSerializer.Serialize(new
        {
            subtitles = Enumerable.Range(1, 600).Select(i => new { url = $"https://cdn.test/{i}.srt", lang = "en" })
        });
        using var provider = new AddonStreamProvider(new Handler(_ => Json(payload)));
        var items = await provider.SubtitlesAsync(Manifest, new("movie", "tt1"), default);
        Assert.Equal(500, items.Count);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private sealed class Handler(Func<Uri, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Headers.Authorization);
            return Task.FromResult(reply(request.RequestUri!));
        }
    }
}
