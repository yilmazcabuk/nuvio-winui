using Nuvio.Application.Library;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Streams;

public sealed class PlaybackSubtitlesTests
{
    private const string First = "https://one.test/private/manifest.json?key=secret";
    private const string Second = "https://two.test/manifest.json";
    private const string Broken = "https://offline.test/manifest.json";
    private static readonly SubtitleCapabilities Supported = new([new([], [])], SubtitleOnly: true);
    private static readonly PlaybackSession Movie = new(1, "tt1", "tt1", "Film") { IsCatalog = true };
    private static readonly TrackLanguages Languages = new("default", "en");

    [Fact]
    public async Task IneligibleSessionsAndProvidersNeverAllocateFilesOrRequestSubtitles()
    {
        var source = new Providers(new(First, [])
        {
            Subtitles = Supported,
            Others =
            [
                new(Second, []) { Enabled = false },
                new(Broken, []) { Subtitles = new([new(["series"], ["tt"]), new(["movie"], ["other:"])]) }
            ]
        });
        var catalog = await source.RestoreAsync();
        Assert.Null(Open(Movie with { IsCatalog = false, VideoId = @"C:\Private\film.mp4" }));
        Assert.Null(Open(Movie with { SeasonNumber = 1 }));
        Assert.Null(Open(Movie with { VideoId = "" }));
        await catalog.RemoveAsync(catalog.Installed[0]);
        Assert.Null(Open(Movie));
        Assert.Empty(source.Calls);

        PlaybackSubtitles? Open(PlaybackSession session) =>
            PlaybackSubtitles.ForSession(catalog, source, () => throw new InvalidOperationException(), session, null, Languages);
    }

    [Fact]
    public async Task LegacyManifestsAreCheckedBeforeSendingTheEpisodeIdAndReleaseHints()
    {
        var source = new Providers(new(First, []) { ManifestLoaded = true, Others = [new(Second, [])] });
        var catalog = await source.RestoreAsync();
        var episode = new PlaybackSession(1, "tt1", "tt1:2:4", "Show", 2, 4) { IsCatalog = true };
        var stream = new StreamOption("HD", "", "https://media.test/private") { Filename = "S02E04.mkv", VideoSize = 45 };
        await using var subtitles = PlaybackSubtitles.ForSession(catalog, source, () => new Files(), episode, stream, Languages)!;
        var results = await subtitles.LoadAsync(default);
        Assert.False(results.Failed);
        Assert.Equal("one.test", Assert.Single(results.Choices).Provider);
        Assert.Equal(["manifest " + First, "subtitles " + First], source.Calls.Where(call => call.EndsWith(First)));
        Assert.Equal("manifest " + Second, Assert.Single(source.Calls, call => call.EndsWith(Second)));
        Assert.Equal(new SubtitleRequest("series", "tt1:2:4", stream), source.Request);

        source.Calls.Clear();
        await using var next = PlaybackSubtitles.ForSession(catalog, source, () => new Files(), Movie, null, Languages)!;
        await next.LoadAsync(default);
        Assert.Equal("subtitles " + First, Assert.Single(source.Calls));
    }

    [Fact]
    public async Task MovieResultsKeepProviderOrderAndCacheDistinctUrlsDespiteAPartialFailure()
    {
        var source = new Providers(new(First, [])
        {
            Subtitles = Supported,
            Others = [new(Broken, []) { Subtitles = Supported }, new(Second, []) { Subtitles = Supported }]
        });
        var catalog = await source.RestoreAsync();
        await using var subtitles = PlaybackSubtitles.ForSession(catalog, source, () => new Files(), Movie, null, Languages)!;
        var results = await subtitles.LoadAsync(default);
        Assert.Equal(new SubtitleRequest("movie", "tt1"), source.Request);
        Assert.True(results.Failed);
        Assert.Equal(["one.test", "two.test"], results.Choices.Select(choice => choice.Provider));
        Assert.Equal(["en", "tr"], results.Choices.Select(choice => choice.Track.Language));
        Assert.Same(results, await subtitles.LoadAsync(default));
        Assert.Equal(3, source.Calls.Count);
        await subtitles.LoadAsync(default, refresh: true);
        Assert.Equal(6, source.Calls.Count);
    }

    [Fact]
    public async Task CancellingAnActiveLookupPropagatesToTheCaller()
    {
        var source = new Providers(new(First, []) { Subtitles = Supported }) { WaitForCancellation = true };
        var catalog = await source.RestoreAsync();
        await using var subtitles = PlaybackSubtitles.ForSession(catalog, source, () => new Files(), Movie, null, Languages)!;
        using var stop = new CancellationTokenSource();
        var pending = subtitles.LoadAsync(stop.Token);
        Assert.Single(source.Calls);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task ChangesToInstalledProvidersInvalidatePendingAndFutureDownloadsOfOldChoices()
    {
        var source = new Providers(new(First, []) { Subtitles = Supported });
        var catalog = await source.RestoreAsync();
        var files = new Files();
        await using (var subtitles = PlaybackSubtitles.ForSession(catalog, source, () => files, Movie, null, Languages)!)
        {
            var choice = Assert.Single((await subtitles.LoadAsync(default)).Choices);
            var download = subtitles.DownloadAsync(choice, default);
            Assert.False(download.IsCompleted);
            await catalog.DisconnectAsync();
            await Assert.ThrowsAsync<StreamDiscoveryException>(() =>
                subtitles.DownloadAsync(choice, default).WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Empty((await subtitles.LoadAsync(default)).Choices);
            files.Ready.SetResult("track.en.srt");
            await Assert.ThrowsAsync<StreamDiscoveryException>(() => download);
            Assert.Equal(1, files.Calls);
        }
        Assert.True(files.Disposed);
    }

    private sealed class Files : IAddonSubtitleFiles
    {
        public readonly TaskCompletionSource<string> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public bool Disposed;
        public Task<string> DownloadAsync(AddonSubtitle subtitle, CancellationToken ct) { Calls++; return Ready.Task; }
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }

    private sealed class Providers(SavedCatalog saved) : IStreamProvider, IAddonSubtitleProvider, IProfileCatalogStore
    {
        public readonly List<string> Calls = [];
        public SubtitleRequest? Request;
        public bool WaitForCancellation;

        public async Task<ProfileCatalog> RestoreAsync()
        {
            var catalog = new ProfileCatalog(new(this), this);
            await catalog.RestoreAsync();
            return catalog;
        }

        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) => Task.FromResult<SavedCatalog?>(saved);
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => Task.CompletedTask;
        public string ValidateProvider(string url) => url;
        public Task<AddonManifest> ManifestAsync(string manifest, bool allowSearch, CancellationToken ct)
        {
            Calls.Add("manifest " + manifest);
            return Task.FromResult(new AddonManifest([], manifest == First ? Supported : new([])));
        }

        public async Task<IReadOnlyList<AddonSubtitle>> SubtitlesAsync(string manifest, SubtitleRequest request, CancellationToken ct)
        {
            Calls.Add("subtitles " + manifest);
            Request = request;
            if (WaitForCancellation) await Task.Delay(Timeout.Infinite, ct);
            if (manifest == Broken) throw new StreamDiscoveryException("Offline");
            var english = new AddonSubtitle("https://cdn.test/1", "en");
            return manifest == First ? [english] : [english, new("https://cdn.test/2", "tr")];
        }

        public Task<IReadOnlyList<AddonCatalog>> CatalogsAsync(string manifest, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<LibraryTitle>> ReadCatalogAsync(string manifest, AddonCatalog catalog, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<Episode>> EpisodesAsync(string manifest, string id, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<StreamOption>> StreamsAsync(string manifest, string type, string videoId, CancellationToken ct) => throw new NotSupportedException();
    }
}
