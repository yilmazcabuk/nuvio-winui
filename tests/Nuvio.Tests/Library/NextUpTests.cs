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
    public void PremiereWindowUsesExactInstantsAndRequiresTheFirstEpisode()
    {
        var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var pilot = new Episode("pilot", 1, 1, "First");
        NextUp? At(DateTimeOffset release, bool upcoming = true) =>
            SeriesPremiere.Suggest("show", pilot with { Released = release }, now, upcoming);
        Assert.Null(SeriesPremiere.Suggest("show", pilot, now, true));
        Assert.Null(SeriesPremiere.Suggest("show", pilot with { Number = 2, Released = now }, now, true));
        Assert.Null(SeriesPremiere.Suggest("show", pilot with { Season = 2, Released = now }, now, true));
        Assert.Null(At(now.AddDays(-7).AddTicks(-1)));
        Assert.Equal(now.AddDays(-7).ToUnixTimeMilliseconds(), At(now.AddDays(-7), false)!.WatchedAt);
        Assert.Equal(now.ToUnixTimeMilliseconds(), At(now, false)!.WatchedAt);
        Assert.Null(At(now.AddTicks(1), false));
        Assert.Equal(new NextUp(new("show", 1, 0), 0), At(now.AddDays(7)));
        Assert.Null(At(now.AddDays(7).AddTicks(1)));
    }

    [Fact]
    public void SeriesIdsAreExtractedOnlyFromKnownEpisodeForms()
    {
        Assert.Equal("tt43650265", SeriesPremiere.VideoSeriesId("tt43650265:1:2"));
        Assert.Equal("kitsu:51011", SeriesPremiere.VideoSeriesId("kitsu:51011:3"));
        Assert.Null(SeriesPremiere.VideoSeriesId("channel:51011:3"));
        Assert.Null(SeriesPremiere.VideoSeriesId("tt-original:1:2"));
        Assert.Null(SeriesPremiere.VideoSeriesId("mal:63292"));
    }

    [Fact]
    public void FurthestRegularCompletionWinsOverNewerSpecialsOrRewatches()
    {
        var seed = NextUp.From([Row(1, 1, 9), Row(0, 5, 10), Row(2, 1, 8), Row(1, 7, 3)]);
        Assert.Equal(new NextUp(new("series", 2, 1), 8), seed);
        Assert.Null(NextUp.From([Row(0, 1, 1)]));
        Assert.Null(NextUp.From([Row(1, 2, 9) with { Session = new(2, "file", "file", "Local") }]));
    }

    [Fact]
    public void RecentRewatchPreferenceUsesSeasonAndEpisodeAsTieBreakers()
    {
        PlaybackProgress[] rows = [Row(1, 1, 40), Row(3, 5, 20), Row(2, 2, 40), Row(2, 3, 40), Row(0, 7, 50)];
        Assert.Equal(new NextUp(new("series", 2, 3), 40), NextUp.From(rows, preferFurthestEpisode: false));
        Assert.Equal(new NextUp(new("series", 3, 5), 20), NextUp.From(rows, preferFurthestEpisode: true));
        Assert.Equal(50, NextUp.From([Row(1, 2, 10), Row(1, 2, 50)])!.WatchedAt);
        Assert.Null(NextUp.From([.. rows, Row(1, 5, 40, false)], preferFurthestEpisode: false));
        var invalid = rows[0] with { Session = rows[0].Session with { ParentMetaId = "TmDb:" } };
        Assert.Null(NextUp.From([invalid]));
    }

    [Fact]
    public void UpcomingEpisodesHaveASevenCalendarDayWindowOnlyAtSeasonRollover()
    {
        var seed = NextUp.From([Row(1, 1, 2)])!;
        var first = new Episode("first", 1, 1, "Start");
        var upcoming = new Episode("future", 1, 2, "Next") { Released = Now.AddDays(15) };
        Assert.Null(seed.Resolve([first, upcoming], Now));
        Assert.Same(upcoming, seed.Resolve([first, upcoming], Now, showUnairedNextUp: true));
        var nextSeason = upcoming with { Season = 2, Number = 1, Released = Now.AddDays(7).AddHours(20) };
        Assert.Same(nextSeason, seed.Resolve([first, nextSeason], Now, showUnairedNextUp: true));
        Assert.Null(seed.Resolve([first, nextSeason with { Released = Now.AddDays(8) }], Now, true));
        Assert.Null(seed.Resolve([first, nextSeason with { Released = null }], Now, true));
        Assert.NotNull(seed.Resolve([first, upcoming with { Released = null }], Now));
    }

    [Fact]
    public void AbsoluteNumberingUsesOnlyUnambiguousRegularEpisodesWhenAnExactMatchIsAbsent()
    {
        var special = new Episode("special", 0, 1, "Special");
        var first = new Episode("first", 1, 1, "Start");
        var second = new Episode("second", 1, 2, "Finale");
        var third = new Episode("third", 2, 1, "Return");
        var fourth = new Episode("fourth", 2, 2, "Next");
        var seed = NextUp.From([Row(1, 3, 1)])!;
        Assert.Same(fourth, seed.Resolve([special, first, second, third, fourth], Now));
        Assert.Null(seed.Resolve([first, second, third, third, fourth], Now));
        Assert.Null(seed.Resolve([second, third, fourth, fourth with { Number = 3 }], Now));
        Assert.Null(seed.Resolve([first, second, third], Now));
        var exact = new Episode("exact", 1, 3, "End");
        var premiere = third with { Released = Now };
        Assert.Same(premiere, seed.Resolve([first, second, exact, premiere, fourth], Now));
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
