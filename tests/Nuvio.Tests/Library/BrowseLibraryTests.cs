using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;
using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Library;

public sealed class BrowseLibraryTests
{
    [Fact]
    public void LocalProgressUsesThePathDespiteDuplicateTitles()
    {
        var first = new LocalVideo(@"C:\First\Episode.mp4", "Episode");
        var second = new LocalVideo(@"C:\Second\Episode.mp4", "Episode");
        var id = first.Path.ToUpperInvariant();
        var session = new PlaybackSession(1, id, id, "Episode");
        var current = PlaybackProgress.Capture(session, 32000, 150000, false, 200)!;
        var older = PlaybackProgress.Capture(session, 25000, 150000, false, 100)!;
        var remote = new LibraryTitle("remote", "movie", "Episode");
        var results = BrowseLibrary.Project([first, second], [current, older], [remote]);
        Assert.Same(current, results[0].Progress);
        Assert.True(results[0].CanResume);
        Assert.Null(results[1].Progress);
        Assert.Same(remote, results[2].Title);
        Assert.False(results[2].CanResume);
        Assert.Null(results[2].File);
    }
}
