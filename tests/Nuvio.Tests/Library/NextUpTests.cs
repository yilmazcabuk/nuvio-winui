using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Library;

public sealed class NextUpTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static PlaybackProgress Row(int season, int number, long time, bool completed = true) =>
        new(new PlaybackSession(2, "series", $"v{number}", "Example", season, number) { IsCatalog = true },
            $"s{season}e{number}", completed ? 0 : 18000, 500000, time, completed);

    [Fact]
    public void FurthestRegularCompletionWinsOverNewerSpecialsOrRewatches()
    {
        var seed = NextUp.From([Row(1, 1, 9), Row(0, 5, 10), Row(2, 1, 8), Row(1, 7, 3)]);
        Assert.Equal(new NextUp(new("series", 2, 1), 8), seed);
        Assert.Null(NextUp.From([Row(0, 1, 1)]));
        Assert.Null(NextUp.From([Row(1, 2, 9) with { Session = new(2, "file", "file", "Local") }]));
    }

    [Fact]
    public void AManualMarkUsesItsWatchTimeButNeverDisplacesANewerResume()
    {
        var marked = Row(1, 1, 3, false).MarkWatched(true, 8);
        Assert.Equal(8, NextUp.From([marked, Row(1, 2, 7, false)])!.WatchedAt);
        Assert.Null(NextUp.From([marked, Row(1, 2, 8, false)]));
        Assert.Null(NextUp.From([marked, Row(1, 2, 9, false).SetHidden(true)]));
        Assert.Null(NextUp.From([marked.MarkWatched(false, 10)]));
        Assert.Null(NextUp.From([Row(1, 1, 9, false) with { Watched = new(1, 5) }]));
    }

    [Fact]
    public void SelectsReleasedEpisodesAcrossSeasonsByNumberAndRejectsAmbiguity()
    {
        var seed = NextUp.From([Row(1, 1, 1)])!;
        var first = new Episode("changed", 1, 1, "Start");
        var next = new Episode("new", 2, 1, "Return") { Released = Now.AddDays(1) };
        Assert.Null(seed.Resolve([first, next], Now));
        Assert.Equal(next, seed.Resolve([first, next], Now.AddDays(1)));
        Assert.Null(seed.Resolve([next], Now.AddDays(1)));
        Assert.Null(seed.Resolve([first, first, next], Now.AddDays(1)));
        Assert.Null(seed.Resolve([first, next, next with { VideoId = "other" }], Now.AddDays(1)));
        Assert.Null(seed.Resolve([first], Now));
    }
}
