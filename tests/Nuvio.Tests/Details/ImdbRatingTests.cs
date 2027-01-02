using System.IO.Compression;
using System.Net;
using System.Text;
using Nuvio.Infrastructure.Metadata;

namespace Nuvio.Tests.Details;

public sealed class ImdbRatingTests
{
    [Fact]
    public async Task CachedCinemetaMoviesCanFillAnEmptyScoreWithoutChangingProviderData()
    {
        using var fixture = new MetadataFixture
        {
            Payload = """{"meta":{"id":"tt1234567","type":"movie","imdbRating":""}}"""
        };
        var movie = fixture.Title with { ContentType = "movie", Status = "Completed" };
        var handler = new Handler { Payload = Archive("tt1234567\t6.2\t470\n") };
        using var client = new HttpClient(handler);
        var service = fixture.Service(portraits: new ImdbPortraits(client), ratings: new ImdbRatings(fixture.Root, client, fixture));
        await fixture.InstallAsync("https://v3-cinemeta.strem.io/manifest.json");
        await service.LoadAsync(movie);
        var cached = await service.LoadForDisplayAsync(movie, default);
        Assert.Null(cached.Data.Title.ImdbRating);
        Assert.Equal(0, handler.Requests);
        Assert.Null(await service.MissingRatingAsync(cached with { PublicCredits = false }, default));
        Assert.Null(await service.MissingRatingAsync(cached with { Data = cached.Data with { ImdbId = "tt9876543" } }, default));
        Assert.Null(await service.MissingRatingAsync(await service.LoadAsync(movie with { ImdbRating = 7.3f }), default));
        Assert.Equal(0, handler.Requests);

        Assert.Equal(6.2f, await service.MissingRatingAsync(cached, default));
        Assert.Equal(1, handler.Requests);
        Assert.Null((await service.LoadAsync(movie)).Data.Title.ImdbRating);
    }

    [Fact]
    public async Task ASharedDailyArchiveMatchesOnlyTheExactTitleId()
    {
        using var fixture = new MetadataFixture { Now = DateTimeOffset.UtcNow.AddMinutes(1) };
        var handler = new Handler { Payload = Archive("tt12345678\t7.2\t30\ntt1234567890\t8.5\t45\n") };
        using var client = new HttpClient(handler);
        var ratings = new ImdbRatings(fixture.Root, client, fixture);
        Assert.Equal(7.2f, await ratings.FindAsync("tt12345678", default));
        Assert.Null(await ratings.FindAsync("tt1234567", default));

        handler.Payload = Archive("tt1234567890\t8.6\t52\n");
        fixture.Now = fixture.Now.AddHours(23);
        var reopened = new ImdbRatings(fixture.Root, client, fixture);
        Assert.Equal(8.5f, await reopened.FindAsync("tt1234567890", default));
        Assert.Equal(1, handler.Requests);
        fixture.Now = fixture.Now.AddHours(2);
        Assert.Equal(8.6f, await reopened.FindAsync("tt1234567890", default));
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task MalformedScoresDoNotHideOtherTitlesOrSupplyAnInvalidBadge()
    {
        using var fixture = new MetadataFixture();
        using var client = new HttpClient(new Handler
        {
            Payload = Archive("tt1000001\t0\t30\ntt1000002\t10.1\t30\ntt1000003\tbad\t30\ntt1000004\t10.0\t30\n")
        });
        var ratings = new ImdbRatings(fixture.Root, client, TimeProvider.System);
        foreach (var id in new[] { "tt1000001", "tt1000002", "tt1000003" })
            Assert.Null(await ratings.FindAsync(id, default));
        Assert.Equal(10f, await ratings.FindAsync("tt1000004", default));
    }

    [Fact]
    public async Task ACancelledSlideDoesNotRestartTheArchiveOrLoseARowSplitAcrossBlocks()
    {
        using var fixture = new MetadataFixture();
        using var stop = new CancellationTokenSource();
        var handler = new Handler
        {
            Payload = Archive(string.Concat(Enumerable.Repeat("tt1000001\t7.0\t1\n", 4094)) + "tt1234567\t8.1\t45\n"),
            OnRequest = stop.Cancel
        };
        using var client = new HttpClient(handler);
        var ratings = new ImdbRatings(fixture.Root, client, TimeProvider.System);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ratings.FindAsync("tt1000001", stop.Token));
        Assert.Equal(8.1f, await ratings.FindAsync("tt1234567", default));
        Assert.Equal(1, handler.Requests);
    }

    [Fact]
    public async Task InvalidIdsAndCancelledLookupsDoNotStartADownload()
    {
        using var fixture = new MetadataFixture();
        var handler = new Handler();
        using var client = new HttpClient(handler);
        var ratings = new ImdbRatings(fixture.Root, client, TimeProvider.System);
        foreach (var id in new[] { "nm1234567", "tt123456", "tt12345678901", "tt123456７", "tt1234567?token=x" })
            Assert.Null(await ratings.FindAsync(id, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ratings.FindAsync("tt1234567", new(true)));
        Assert.Equal(0, handler.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrCorruptArchivesLeaveTheScoreUnavailable(bool corrupt)
    {
        using var fixture = new MetadataFixture();
        using var client = new HttpClient(new Handler { Payload = corrupt ? "not gzip"u8.ToArray() : null });
        Assert.Null(await new ImdbRatings(fixture.Root, client, TimeProvider.System).FindAsync("tt1234567", default));
    }

    private static byte[] Archive(string rows)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
            gzip.Write(Encoding.UTF8.GetBytes("tconst\taverageRating\tnumVotes\n" + rows));
        return output.ToArray();
    }

    private sealed class Handler : HttpMessageHandler
    {
        public byte[]? Payload { get; set; }
        public Action? OnRequest { get; set; }
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            OnRequest?.Invoke();
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://datasets.imdbws.com/title.ratings.tsv.gz", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            Assert.Null(request.Content);
            return Task.FromResult(Payload == null ? new HttpResponseMessage(HttpStatusCode.BadGateway)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Payload) });
        }
    }
}
