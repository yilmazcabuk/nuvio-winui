using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Library;

public sealed class ThumbnailTests
{
    private static readonly ProfileSettings Protected = new(BlurNextUp: true);
    private static readonly LibraryTitle Show = new("show", "series", "Drama") { Poster = "poster", Background = "hero" };
    private static readonly Episode Preview = new("second", 1, 2, "Return") { Thumbnail = "frame" };

    [Fact]
    public void HideOnlyDistinctEpisodeImagesWhenEnabled()
    {
        var entry = new LibraryEntry(Show, null, null);
        Assert.True(LibraryQuery.ShouldBlurThumbnail(entry, Preview, Protected));
        Assert.False(LibraryQuery.ShouldBlurThumbnail(entry, Preview, new()));
        Assert.False(LibraryQuery.ShouldBlurThumbnail(entry, Preview, Protected with { UseEpisodeThumbnails = false }));
        Assert.False(LibraryQuery.ShouldBlurThumbnail(entry, Preview, Protected with { WatchStyle = ContinueWatchingStyle.Poster }));
        foreach (var image in new[] { " poster ", "hero", " ", null })
            Assert.False(LibraryQuery.ShouldBlurThumbnail(entry, Preview with { Thumbnail = image }, Protected));
    }

    [Fact]
    public void WideKeepsTheSeriesPosterAndOnlyBlursAnEpisodeFallback()
    {
        var wide = Protected with { WatchStyle = ContinueWatchingStyle.Wide };
        var entry = new LibraryEntry(Show, null, null);
        Assert.Equal(Preview.Thumbnail, LibraryQuery.ContinuationThumbnail(entry, Preview, Protected));
        Assert.Null(LibraryQuery.ContinuationThumbnail(entry, Preview, wide));
        Assert.False(LibraryQuery.ShouldBlurThumbnail(entry, Preview, wide));

        var missing = entry with { Title = Show with { Poster = " " } };
        Assert.Equal(Preview.Thumbnail, LibraryQuery.ContinuationThumbnail(missing, Preview, wide));
        Assert.True(LibraryQuery.ShouldBlurThumbnail(missing, Preview, wide));
        Assert.Null(LibraryQuery.ContinuationThumbnail(missing, Preview, wide with { UseEpisodeThumbnails = false }));
        Assert.Null(LibraryQuery.ContinuationThumbnail(missing, Preview, wide with { WatchStyle = ContinueWatchingStyle.Poster }));
    }

    [Fact]
    public void PreviousCompletionDoesNotExposeTheFollowingEpisode()
    {
        var previous = new PlaybackSession(1, "show", "one", "Drama", 1, 1) { IsCatalog = true };
        var completed = PlaybackProgress.Capture(previous, 175000, 180000, true, 1)!;
        var partial = PlaybackProgress.Capture(previous with { VideoId = "old-id", EpisodeNumber = 2 },
            24000, 180000, false, 2)!;
        var entry = Assert.Single(BrowseLibrary.Project([], [completed, partial], [Show]));
        Assert.True(LibraryQuery.ShouldBlurThumbnail(entry, Preview, Protected));
        Assert.False(LibraryQuery.ShouldBlurThumbnail(entry, Preview with { Number = 1 }, Protected));
        var replay = partial with { Watched = new(1, 1) };
        Assert.False(LibraryQuery.ShouldBlurThumbnail(Assert.Single(BrowseLibrary.Project([], [replay], [Show])), Preview, Protected));
    }
}
