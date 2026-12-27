using Nuvio.Application.Details;
using Nuvio.Application.Library;
using Nuvio.Domain.Metadata;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Details;

public sealed class EpisodeCardTests
{
    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    public void HideUnwatchedEpisodeSummaryAndRatingUntilRevealed(bool blur, bool watched, bool reveal, bool obscured)
    {
        using var f = new MetadataFixture();
        var video = new Episode("fresh-id", 1, 1, "Pilot") { Released = f.Now };
        var session = new PlaybackSession(1, f.Title.ContentId, "old-id", f.Title.Name, 1, 1) { IsCatalog = true };
        var record = new PlaybackProgress(session, session.DefaultProgressKey(), 120000, 240000, 100, watched);
        var entry = Assert.Single(BrowseLibrary.Project([], [record], [f.Title], []));
        var row = new EpisodeDetails(video, "An important event", 8.5f);
        var settings = new ProfileSettings(BlurNextUp: blur);
        var card = EpisodeCard.Create(entry, row, settings, f.Now, reveal);
        Assert.Equal(watched, card.Watched);
        Assert.Equal(watched ? 100 : 50, card.Progress);
        Assert.Equal(obscured, card.Obscured);
        Assert.Equal(obscured ? null : row.Overview, card.Synopsis);
        Assert.Equal(obscured ? null : row.Rating, card.Rating);
        Assert.False(card.Upcoming);
        Assert.True(EpisodeCard.Create(entry, row, settings, f.Now.AddTicks(-1)).Upcoming);
    }
}
