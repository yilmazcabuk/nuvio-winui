using Nuvio.Domain.Party;
using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Party;

public sealed class PartySyncTests
{
    private static PartyPlayback State => new(5, false, 10_000, 5_000, Guid.Empty, "movie|tt1||");

    [Theory]
    [InlineData(0, false, false, null, 1)]
    [InlineData(250, false, false, null, 1)]
    [InlineData(251, false, false, null, .95)]
    [InlineData(-1500, false, false, null, 1.05)]
    [InlineData(1501, false, false, 10000L, 1)]
    [InlineData(-81, true, false, null, 1.05)]
    [InlineData(80, true, false, null, 1)]
    [InlineData(500, true, true, null, 1)]
    [InlineData(501, true, true, 10000L, 1)]
    public void CorrectionUsesHysteresisBeforeSeeking(int drift, bool nudging, bool paused, long? seek, double rate)
    {
        var correction = (State with { Paused = paused }).Correction(10_000 + drift, 5_000, 100_000, nudging);
        Assert.Equal(seek, correction.Seek);
        Assert.Equal(rate, correction.Rate);
    }

    [Fact]
    public void PlaybackClampsToDurationAndOnlyANewerRevisionSupersedesTheCurrentState()
    {
        Assert.Equal(10_000, State.Position(4_000));
        Assert.Equal(12_000, State.Position(20_000, 12_000));
        Assert.Equal(13_000, (State with { Rate = 1.5 }).Position(7_000));
        Assert.False(State.IsNewerThan(State));
        Assert.False((State with { MemberId = Guid.NewGuid() }).IsNewerThan(State));
        Assert.True((State with { Seq = 6 }).IsNewerThan(State));
        Assert.False((State with { Seq = 4 }).IsNewerThan(State));
        Assert.False((State with { Rate = double.NaN }).ValidFor("movie|tt1||"));
        Assert.False(State.ValidFor("movie|tt2||"));
    }

    [Fact]
    public void NeverSharesLocalOrPrivateSourceKeys()
    {
        var local = new PlaybackSession(1, "tt123", "https://video.invalid/?token=hidden", "Film");
        Assert.Null(PartyMedia.From(local));
        var catalog = local with { IsCatalog = true, SeasonNumber = 2, EpisodeNumber = 4 };
        var media = PartyMedia.From(catalog)!;
        Assert.Equal("series|tt123|2|4", media.Key);
        Assert.DoesNotContain("hidden", media.ToString());
        Assert.Null(PartyMedia.From(catalog with { ParentMetaId = local.VideoId }));
        Assert.Null(PartyMedia.From(catalog with { EpisodeNumber = null }));
        Assert.Equal("ABC234", PartySnapshot.ParseCode("abc 234"));
        Assert.Null(PartySnapshot.ParseCode("../234"));
    }
}
