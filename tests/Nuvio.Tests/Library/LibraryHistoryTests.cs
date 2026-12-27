using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Playback;

namespace Nuvio.Tests.Library;

public sealed class LibraryHistoryTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nuvio-library-history-");

    private PlaybackProgressService Progress() =>
        new(new JsonPlaybackProgressStore(directory.FullName), TimeProvider.System);
    private BrowseLibrary Open(int slot = 1) =>
        new(new(new JsonLocalLibraryStore(directory.FullName)), Progress(), slot);

    [Fact]
    public async Task ChangingOneEpisodeDoesNotMarkAnEntireSeason()
    {
        var show = new LibraryTitle("show", "Series", "A series");
        var entry = new LibraryEntry(show, null, null);
        var episode = new Episode("provider:id", 3, 4, "Part four");
        var library = Open();
        await library.MarkWatchedAsync(entry, episode, true);
        var saved = Assert.Single(await Open().LoadAsync([show]));
        Assert.True(saved.ProgressFor(episode)?.IsCompleted);
        Assert.Null(saved.ProgressFor(episode with { Number = 5 }));
        await library.MarkWatchedAsync(saved, episode with { VideoId = "changed" }, false);
        var restored = Assert.Single(await Open().LoadAsync([show]));
        Assert.False(restored.WasWatched);
        Assert.False(restored.CanResume);
        await Assert.ThrowsAsync<ArgumentException>(() => library.MarkWatchedAsync(entry, null, true));
    }

    [Fact]
    public async Task HidingThenRestoringPreservesTheExactProfilePosition()
    {
        var film = new LibraryTitle("film", "movie", "Movie");
        var session = new PlaybackSession(1, "film", "film", "Movie") { IsCatalog = true };
        await Progress().RecordAsync(session, 48000, 150000);
        var library = Open();
        var original = Assert.Single(await library.LoadAsync([film]));
        await Assert.ThrowsAsync<ArgumentException>(() => Open(2).SetHiddenAsync(original, true));
        await library.SetHiddenAsync(original, true);
        var hidden = Assert.Single(await Open().LoadAsync([film]));
        Assert.True(hidden.CanToggleHistory);
        Assert.Empty(LibraryQuery.ContinueWatching([hidden]));
        await library.SetHiddenAsync(hidden, false);
        var restored = Assert.Single(LibraryQuery.ContinueWatching(await Open().LoadAsync([film])));
        Assert.Equal(48000, restored.Progress!.ResumePosition(0));
    }

    public void Dispose() => directory.Delete(recursive: true);
}
