using Nuvio.Application.Library;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Library;

public sealed class NextUpResolverTests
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
    public async Task InitialLookupsAreBoundedToTheMostRecentCompletions()
    {
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, TimeProvider.System);
        var entries = Enumerable.Range(1, 100).Select(i => Show($"id{i}", i)).ToArray();
        var results = await resolver.ResolveAsync(entries, [], default).ToArrayAsync();
        Assert.Equal(32, source.Requests);
        Assert.Equal(69, results.Min(r => r.ContinueAt));
    }

    private sealed class Source : IStreamProvider, IProfileCatalogStore
    {
        public Task Block { get; set; } = Task.CompletedTask;
        public int Requests { get; private set; }
        public string ValidateProvider(string url) => url;
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) =>
            Task.FromResult<SavedCatalog?>(new("provider", []));
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<AddonCatalog>> CatalogsAsync(string manifest, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AddonCatalog>>([]);
        public async Task<IReadOnlyList<Episode>> EpisodesAsync(string manifest, string seriesId, CancellationToken ct)
        {
            Requests++;
            if (seriesId == "slow") await Block.WaitAsync(ct);
            if (seriesId == "broken") throw new StreamDiscoveryException("Unavailable");
            return [new("new", 1, 2, "Next"), new("reassigned", 1, 1, "First")];
        }
        public Task<IReadOnlyList<LibraryTitle>> ReadCatalogAsync(string manifest, AddonCatalog catalog, CancellationToken ct) =>
            throw new InvalidOperationException();
        public Task<IReadOnlyList<StreamOption>> StreamsAsync(string manifest, string type, string videoId, CancellationToken ct) =>
            throw new InvalidOperationException();
    }
}
