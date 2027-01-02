using Nuvio.Application.Details;
using Nuvio.Infrastructure.Metadata;

namespace Nuvio.Tests.Details;

public sealed class TomatometerLoadingTests
{
    private const string Cinemeta = "https://v3-cinemeta.strem.io/manifest.json";
    private static readonly Tomatometer Score = new(83, "tv/series", null);

    [Fact]
    public async Task LeavingHomeCancelsOnlyItsWaitAndDetailsReusesThePendingScore()
    {
        using var fixture = new MetadataFixture();
        await fixture.InstallAsync(Cinemeta);
        var source = new Source();
        var service = fixture.Service(portraits: new ImdbPortraits(), tomatoes: source);
        var title = await service.LoadAsync(fixture.Title);
        fixture.Requests.Clear();

        using var stop = new CancellationTokenSource();
        var preview = service.PreviewTomatometerAsync(fixture.Title, stop.Token);
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var details = service.TomatometerAsync(title, default);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => preview.WaitAsync(TimeSpan.FromSeconds(3)));
        source.Release.SetResult();
        Assert.Equal(Score, await details);

        var replay = service.PreviewTomatometerAsync(fixture.Title, default);
        Assert.True(replay.IsCompletedSuccessfully);
        Assert.Equal(Score, await replay);
        var reopened = fixture.Service(portraits: new ImdbPortraits(), tomatoes: source);
        Assert.Equal(Score, await reopened.PreviewTomatometerAsync(fixture.Title, default));
        Assert.Equal(1, source.Calls);
        Assert.Empty(fixture.Requests);
    }

    [Fact]
    public async Task InstallingCinemetaAloneDoesNotExposeUnverifiedOrExpiredTitles()
    {
        using var fixture = new MetadataFixture();
        await fixture.InstallAsync(Cinemeta);
        var source = new Source();
        source.Release.SetResult();
        var service = fixture.Service(portraits: new ImdbPortraits(), tomatoes: source);
        Assert.Null(await service.PreviewTomatometerAsync(fixture.Title, default));
        await service.LoadAsync(fixture.Title);
        fixture.Now = fixture.Now.AddHours(7);
        Assert.Null(await service.PreviewTomatometerAsync(fixture.Title, default));
        Assert.Equal(0, source.Calls);
    }

    [Fact]
    public async Task SwitchingToAPrivateProviderDiscardsThePendingPublicResult()
    {
        using var fixture = new MetadataFixture();
        await fixture.InstallAsync(Cinemeta);
        var source = new Source();
        var service = fixture.Service(portraits: new ImdbPortraits(), tomatoes: source);
        await service.LoadAsync(fixture.Title);
        var pending = service.PreviewTomatometerAsync(fixture.Title, default);
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await fixture.ConnectAsync("private");
        source.Release.SetResult();
        Assert.Null(await pending);
        Assert.Null(await service.PreviewTomatometerAsync(fixture.Title, default));
        Assert.Null(await service.TomatometerAsync(await service.LoadAsync(fixture.Title), default));
        Assert.Equal(1, source.Calls);
    }

    private sealed class Source : ITomatometerSource
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;

        public async Task<Tomatometer?> FindTomatometerAsync(string imdbTitleId, string type, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            Started.TrySetResult();
            await Release.Task.WaitAsync(ct);
            return Score;
        }
    }
}
