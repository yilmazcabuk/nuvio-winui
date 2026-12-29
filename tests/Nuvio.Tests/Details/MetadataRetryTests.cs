namespace Nuvio.Tests.Details;

public sealed class MetadataRetryTests
{
    [Fact]
    public async Task DisplayRecoversFromATransientProviderFailure()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        f.Requests.Clear();
        var payload = f.Payload;
        f.Payload = null;
        f.OnDelay = () => f.Payload = payload;

        var result = await f.Service().LoadForDisplayAsync(f.Title, default);
        Assert.False(result.Offline);
        Assert.Equal(2, result.Data.Episodes.Length);
        Assert.Equal(2, f.Requests.Count);
    }

    [Fact]
    public async Task DisplayRetriesTranslationBeforeGivingUp()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        f.Requests.Clear();
        f.Payload = """{"meta":{"name":"Film"}}""";
        var movie = f.Title with { ContentType = "movie", ContentId = "tmdb:23" };
        var calls = 0;
        f.Tmdb = _ => ++calls == 1 ? null : """{"id":23,"title":"Translated"}""";

        var result = await f.Service("en-US").LoadForDisplayAsync(movie, default);
        Assert.False(result.TranslationFailed);
        Assert.Equal("Translated", result.Data.Title.Name);
        Assert.Equal(2, calls);
        Assert.Single(f.Requests, uri => uri.Host == "fixture.example");
    }

    [Fact]
    public async Task DisplayKeepsSavedEpisodesAfterOneUnsuccessfulRetry()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        var service = f.Service();
        var saved = await service.LoadAsync(f.Title);
        f.Now = f.Now.AddDays(1);
        f.Requests.Clear();
        f.Payload = null;

        var result = await service.LoadForDisplayAsync(f.Title, default);
        Assert.True(result.Offline);
        Assert.Equal(saved.FetchedAt, result.FetchedAt);
        Assert.Equal(2, result.Data.Episodes.Length);
        Assert.Equal(2, f.Requests.Count);
    }

    [Fact]
    public async Task LeavingDuringTheDelayCancelsTheRetry()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        f.Requests.Clear();
        f.Payload = null;
        using var cancel = new CancellationTokenSource();
        f.OnDelay = cancel.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Service().LoadForDisplayAsync(f.Title, cancel.Token));
        Assert.Single(f.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingCreditsAndSaveFailuresDoNotRepeatSuccessfulFetches(bool blockSave)
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        f.Requests.Clear();
        f.Payload = """{"meta":{"name":"Film"}}""";
        if (blockSave) File.WriteAllText(Path.Combine(f.Root, "one"), "blocked");

        var result = await f.Service().LoadForDisplayAsync(f.Title with { ContentType = "movie" }, default);
        Assert.Equal("Film", result.Data.Title.Name);
        Assert.Equal(blockSave, result.SaveFailed);
        Assert.Single(f.Requests);
    }
}
