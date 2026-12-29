using Nuvio.Application.Library;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Library;

public sealed partial class NextUpResolverTests
{
    private readonly Source source = new();

    private static LibraryEntry Show(string id, long time = 10)
    {
        var session = new PlaybackSession(1, id, "previous", "Drama", 1, 1) { IsCatalog = true };
        var watched = new PlaybackProgress(session, id, 0, 0, time, true);
        return Assert.Single(BrowseLibrary.Project([], [watched], [new(id, "series", id)]));
    }

    [Fact]
    public async Task ResolvesOnlyCurrentProfileMetadataAndKeepsCheckpointsUntouched()
    {
        var catalog = new ProfileCatalog(new(source), source);
        var resolver = new NextUpResolver(catalog, TimeProvider.System);
        var show = Show("first");
        Assert.Empty(await resolver.ResolveAsync([show], [], default).ToArrayAsync());
        await catalog.RestoreAsync();
        var hidden = Assert.Single(await resolver.ResolveAsync([show], [show.Completion!.Key], default).ToArrayAsync());
        Assert.True(hidden.NextUpHidden);
        Assert.Empty(LibraryQuery.ContinueWatching([hidden]));
        Assert.Equal(0, source.Requests);
        var suggestions = await resolver.ResolveAsync([show, show, Show("second", 20)], [], default).ToArrayAsync();
        Assert.Equal("second", LibraryQuery.ContinueWatching(suggestions)[0].Title.ContentId);
        var next = suggestions.Single(s => s.Title.ContentId == "first");
        Assert.Equal(1, LibraryQuery.NextUpPosition(suggestions.Where(s => s != next), next));
        Assert.Equal(-1, LibraryQuery.NextUpPosition(suggestions, hidden));
        Assert.Equal(2, next.NextEpisode!.Number);
        Assert.False(next.CanResume);
        Assert.Same(show.Progress, next.Progress);
        Assert.Null(next.ProgressFor(next.NextEpisode));
        Assert.Single(await resolver.ResolveAsync([show], [], default).ToArrayAsync());
        Assert.Equal(2, source.Requests);
        await catalog.ConnectAsync("different");
        Assert.Single(await resolver.ResolveAsync([show], [], default).ToArrayAsync());
        Assert.Equal(3, source.Requests);
    }

    [Fact]
    public async Task ResumeComesBeforeAnEquallyRecentSuggestionWithoutReorderingOtherResumes()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, TimeProvider.System);
        var next = Assert.Single(await resolver.ResolveAsync([Show("show", 20)], [], default).ToArrayAsync());
        LibraryEntry Resume(string id)
        {
            var session = new PlaybackSession(1, id, id, id) { IsCatalog = true };
            return new(new(id, "movie", id), null, new(session, id, 30_000, 180_000, 20, false));
        }
        var first = Resume("z");
        var second = Resume("a");
        Assert.Equal([first, second, next], LibraryQuery.ContinueWatching([next, first, second]));
    }

    [Fact]
    public async Task SlowSeriesCannotBlockOtherTitlesOrPublishAfterChangingProvider()
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.Block = pending.Task;
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, TimeProvider.System);
        var items = resolver.ResolveAsync([Show("slow"), Show("broken"), Show("fast")], [], default);
        await using var iterator = items.GetAsyncEnumerator();
        Assert.True(await iterator.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal("fast", iterator.Current.Title.ContentId);
        await catalog.DisconnectAsync();
        pending.SetResult();
        Assert.False(await iterator.MoveNextAsync());
    }

    [Fact]
    public async Task InitialShelfFinishesBeforeDeferredLookupsAndRemainsCached()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, TimeProvider.System);
        var entries = Enumerable.Range(1, 100).Select(i => Show($"id{i}", i)).ToArray();
        var first = await resolver.ResolveAsync(entries, [], default).Take(32).ToArrayAsync();
        Assert.Equal(32, source.Requests);
        Assert.Equal(69, first.Min(r => r.ContinueAt));
        var results = await resolver.ResolveAsync(entries, [], default).ToArrayAsync();
        Assert.Equal(100, source.Requests);
        Assert.Equal(100, results.DistinctBy(row => row.Title.ContentId).Count());
        Assert.Equal(1, results.Min(r => r.ContinueAt));
        Assert.Equal(100, await resolver.ResolveAsync(entries, [], default).CountAsync());
        Assert.Equal(100, source.Requests);
    }

    [Fact]
    public async Task HiddenAndDuplicateCompletionsNeverConsumeTheThreeHundredLookupBudget()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, TimeProvider.System);
        var entries = Enumerable.Range(1, 340).Select(i => Show($"id{i}", i)).ToArray();
        var hidden = entries.TakeLast(35).Select(s => s.Completion!.Key).ToArray();
        var results = await resolver.ResolveAsync([.. entries, .. entries], hidden, default).ToArrayAsync();
        Assert.Equal(300, source.Requests);
        Assert.Equal(35, results.Count(r => r.NextUpHidden));
        Assert.Equal(6, results.Min(r => r.ContinueAt));
        Assert.DoesNotContain(results, r => r.NextEpisode != null && hidden.Contains(r.Completion!.Key));
    }

    [Fact]
    public async Task CancellationDuringDeferredWorkStopsAllFourRequestsWithoutSchedulingMore()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, TimeProvider.System);
        var entries = Enumerable.Range(1, 100).Select(i => Show($"id{i}", i)).ToArray();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int stopped = 0;
        source.OnRequest = async ct =>
        {
            if (source.Requests <= 32) return;
            if (source.Requests == 36) started.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, ct); }
            finally { if (Interlocked.Increment(ref stopped) == 4) canceled.TrySetResult(); }
        };
        using var cancellation = new CancellationTokenSource();
        var run = resolver.ResolveAsync(entries, [], cancellation.Token).ToArrayAsync().AsTask();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(36, source.Requests);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(36, source.Requests);
    }

    [Fact]
    public async Task ReleasePreferenceAndPremiereInvalidateCachedMisses()
    {
        var clock = new Clock();
        source.Released = clock.Now.AddMinutes(2);
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, clock);
        var show = Show("series");
        Assert.Empty(await resolver.ResolveAsync([show], [], default).ToArrayAsync());
        Assert.Empty(await resolver.ResolveAsync([show], [], default).ToArrayAsync());
        Assert.Equal(1, source.Requests);
        var preview = Assert.Single(await resolver.ResolveAsync([show], [], default, true).ToArrayAsync());
        Assert.Equal(source.Released, preview.NextEpisode!.Released);
        Assert.True(preview.IsUpcoming);
        var cached = Assert.Single(await resolver.ResolveAsync([show], [], default, true).ToArrayAsync());
        Assert.True(cached.IsUpcoming);
        Assert.Same(preview.NextEpisode, cached.NextEpisode);
        Assert.Empty(await resolver.ResolveAsync([show], [], default).ToArrayAsync());
        clock.Now = source.Released.Value;
        var released = Assert.Single(await resolver.ResolveAsync([show], [], default).ToArrayAsync());
        Assert.False(released.IsUpcoming);
        Assert.Equal(4, source.Requests);
    }

    [Fact]
    public async Task CachedPreviewStopsBeingUpcomingAtItsReleaseWithoutAnotherRequest()
    {
        var clock = new Clock();
        source.Released = clock.Now.AddMinutes(1);
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, clock);
        var show = Show("series");
        var before = Assert.Single(await resolver.ResolveAsync([show], [], default, true).ToArrayAsync());
        clock.Now = source.Released.Value;
        var after = Assert.Single(await resolver.ResolveAsync([show], [], default, true).ToArrayAsync());
        Assert.True(before.IsUpcoming);
        Assert.False(after.IsUpcoming);
        Assert.Same(before.NextEpisode, after.NextEpisode);
        Assert.Equal(1, source.Requests);
    }

    [Fact]
    public async Task RecentRewatchPolicyReplacesTheSeedBeforeApplyingDismissalsOrCachedMisses()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, TimeProvider.System);
        var latest = Show("series", 20).Progress!;
        var furthest = latest with
        {
            Session = latest.Session with { EpisodeNumber = 2 },
            ProgressKey = "episode-2", LastUpdatedEpochMs = 10
        };
        var entries = BrowseLibrary.Project([], [latest, furthest], [new("series", "series", "Drama")]);
        Assert.Empty(await resolver.ResolveAsync(entries, [], default).ToArrayAsync());
        var result = Assert.Single(await resolver.ResolveAsync(entries, [new("series", 1, 2)], default,
            preferFurthestEpisode: false).ToArrayAsync());
        Assert.Equal(20, result.ContinueAt);
        Assert.Equal(2, result.NextEpisode!.Number);
        var hidden = Assert.Single(await resolver.ResolveAsync(entries, [new("series", 1, 1)], default,
            preferFurthestEpisode: false).ToArrayAsync());
        Assert.True(hidden.NextUpHidden);
        Assert.Equal(2, source.Requests);
    }

    [Fact]
    public async Task LateProviderAnswersCannotReplaceTheNewProfileCatalog()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, TimeProvider.System);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.Block = gate.Task;
        var show = Show("slow");
        var old = resolver.ResolveAsync([show], [], default).ToArrayAsync().AsTask();
        await catalog.ConnectAsync("replacement");
        source.Block = Task.CompletedTask;
        var fresh = Assert.Single(await resolver.ResolveAsync([show], [], default).ToArrayAsync());
        gate.SetResult();
        Assert.Empty(await old);
        var cached = Assert.Single(await resolver.ResolveAsync([show], [], default).ToArrayAsync());
        Assert.Same(fresh.NextEpisode, cached.NextEpisode);
        Assert.Equal(2, source.Requests);
    }

    [Theory]
    [InlineData(ContinueWatchingOrder.Default, "later,ready,soon", "")]
    [InlineData(ContinueWatchingOrder.Streaming, "ready,soon,later", "")]
    [InlineData(ContinueWatchingOrder.SplitUpcoming, "ready", "soon,later")]
    public async Task MixedArrivalOrderRespectsTheConfiguredShelf(ContinueWatchingOrder order,
        string expectedMain, string expectedUpcoming)
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, new Clock());
        var main = new List<LibraryEntry>();
        var premieres = new List<LibraryEntry>();
        LibraryEntry[] shows = [Show("later", 30), Show("ready", 20), Show("soon", 10)];
        foreach (var (show, days) in shows.Zip(new[] { 4, -1, 1 }))
        {
            source.Released = DateTimeOffset.UnixEpoch.AddDays(days);
            var item = Assert.Single(await resolver.ResolveAsync([show], [], default, true).ToArrayAsync());
            var row = LibraryQuery.SeparateUpcoming(item, order) ? premieres : main;
            row.Insert(LibraryQuery.NextUpPosition(row, item, order), item);
            Assert.False(LibraryQuery.OpenContinuationDetails(item, ContinueWatchingAction.Stream));
            Assert.True(LibraryQuery.OpenContinuationDetails(item, ContinueWatchingAction.Details));
            Assert.Equal(days > 0, LibraryQuery.OpenContinuationDetails(item, ContinueWatchingAction.DetailsForUpcoming));
        }
        Assert.Equal(expectedMain, string.Join(",", main.Select(entry => entry.Title.ContentId)));
        Assert.Equal(expectedUpcoming, string.Join(",", premieres.Select(entry => entry.Title.ContentId)));
    }

    [Fact]
    public async Task ArtworkNeverChangesTheResumeTargetOrReusesANextUpResult()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, new Clock());
        var completed = Show("show");
        var partial = PlaybackProgress.Capture(completed.Progress!.Session, 35000, 600000, false, 40)!;
        var resume = Assert.Single(BrowseLibrary.Project([], [partial], [completed.Title]));
        var hidden = resume with { Progress = partial with { HistoryOnly = true } };
        Assert.Empty(await resolver.ResolveAsync([resume], [], default).ToArrayAsync());
        Assert.Empty(await resolver.ResolveAsync([hidden], [], default, includeResumeArtwork: true).ToArrayAsync());
        Assert.Equal(0, source.Requests);
        var next = Assert.Single(await resolver.ResolveAsync([completed], [], default).ToArrayAsync());
        Assert.Equal(2, next.NextEpisode!.Number);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var enriched = Assert.Single(await resolver.ResolveAsync([resume], [completed.Completion!.Key],
                default, includeResumeArtwork: true).ToArrayAsync());
            Assert.True(enriched.CanResume);
            Assert.Null(enriched.NextEpisode);
            Assert.Equal("https://images.test/one", enriched.ResumeMetadata!.Thumbnail);
            Assert.Equal("reassigned", enriched.ResumeMetadata.VideoId);
            Assert.Same(partial, enriched.Progress);
            Assert.Equal("previous", enriched.Progress!.Session.VideoId);
        }
        Assert.Equal(2, source.Requests);
        var again = Assert.Single(await resolver.ResolveAsync([completed], [], default).ToArrayAsync());
        Assert.Equal(2, again.NextEpisode!.Number);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class Source : IStreamProvider, IProfileCatalogStore
    {
        public SavedCatalog Installed { get; set; } = new("provider", []);
        public Func<string, string, IReadOnlyList<Episode>>? ProviderEpisodes { get; set; }
        public Func<string, IReadOnlyList<Episode>>? Metadata { get; set; }
        public Task Block { get; set; } = Task.CompletedTask;
        public Func<CancellationToken, Task>? OnRequest { get; set; }
        public DateTimeOffset? Released { get; set; }
        public int Requests { get; private set; }
        public string ValidateProvider(string url) => url;
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) =>
            Task.FromResult<SavedCatalog?>(Installed);
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<AddonCatalog>> CatalogsAsync(string manifest, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AddonCatalog>>([]);
        public async Task<IReadOnlyList<Episode>> EpisodesAsync(string manifest, string seriesId, CancellationToken ct)
        {
            Requests++;
            if (OnRequest != null) await OnRequest(ct);
            if (seriesId == "slow") await Block.WaitAsync(ct);
            if (seriesId == "broken") throw new StreamDiscoveryException("Unavailable");
            if (ProviderEpisodes != null) return ProviderEpisodes(manifest, seriesId);
            if (Metadata != null) return Metadata(seriesId);
            return [new("new", 1, 2, "Next") { Released = Released },
                new("reassigned", 1, 1, "First") { Thumbnail = "https://images.test/one" }];
        }
        public Task<IReadOnlyList<LibraryTitle>> ReadCatalogAsync(string manifest, AddonCatalog catalog, CancellationToken ct) =>
            throw new InvalidOperationException();
        public Task<IReadOnlyList<StreamOption>> StreamsAsync(string manifest, string type, string videoId, CancellationToken ct) =>
            throw new InvalidOperationException();
    }
}
