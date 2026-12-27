using Nuvio.Application.Library;
using Nuvio.Domain.Metadata;
using Nuvio.Domain.Shuffle;
using Nuvio.Tests.Details;

namespace Nuvio.Tests.Shuffle;

public sealed class ShuffleCycleTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static EpisodeDetails Row(int n, int season = 1, string? id = null, int days = -1) =>
        new(new(id ?? $"S{season}E{n}", season, n, "Episode") { Released = Now.AddDays(days) });

    [Fact]
    public void EligibilityExcludesSpecialsMalformedFutureDuplicatesPlusWatched()
    {
        EpisodeDetails[] rows = [Row(0), Row(1, 0), Row(2, id: " "), Row(3, days: 1), Row(4), Row(5, days: 0),
            Row(5, id: "duplicate"), Row(6, id: "S1E5")];
        var (selected, _) = ShuffleCycle.Empty.Select(rows, Now, video => video.Number != 4, Guid.NewGuid(), new(10));
        Assert.Equal("S1E5", selected!.VideoId);
        Assert.Null(ShuffleCycle.Empty.Select(rows, Now, _ => false, Guid.NewGuid(), new(10)).Pick);
    }

    [Fact]
    public void CompleteCyclesAvoidImmediateRepeatAcrossBoundary()
    {
        var rows = Enumerable.Range(1, 5).Select(n => Row(n)).ToArray();
        var state = ShuffleCycle.Empty;
        var random = new Random(123);
        for (int cycle = 0; cycle < 4; cycle++)
        {
            var seen = new HashSet<int>();
            for (int n = 0; n < 5; n++)
            {
                var (pick, next) = state.Select(rows, Now, _ => true, Guid.NewGuid(), random);
                Assert.NotEqual(state.Last?.Number, pick!.Number);
                Assert.True(seen.Add(pick.Number));
                state = next;
            }
        }
    }

    [Fact]
    public async Task RestoresVisitWithFreshProviderIdsAcrossRestartPlusCatalogExpansion()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        var visit = Guid.NewGuid();
        var first = new TitleDetails(f.Title, [Row(1), Row(2)]);
        var entry = new LibraryEntry(f.Title, null, null);
        var selected = await f.Service().ShuffleAsync(entry, first, false, visit);
        Assert.False(selected.SaveFailed);
        await f.ConnectAsync("other");
        var expanded = new TitleDetails(f.Title, [Row(1, id: "A"), Row(2, id: "B"), Row(3, id: "C")]);
        var restored = await f.Service().ShuffleAsync(entry, expanded, false, visit);
        Assert.Equal(selected.Pick!.Number, restored.Pick!.Number);
        Assert.NotEqual(selected.Pick.VideoId, restored.Pick.VideoId);
        var next = await f.Service().ShuffleAsync(entry, expanded, false, Guid.NewGuid());
        Assert.NotEqual(restored.Pick.Number, next.Pick!.Number);
        var after = await f.Service().ShuffleAsync(entry, expanded, false, Guid.NewGuid());
        Assert.Equal(3, new[] { restored.Pick.Number, next.Pick.Number, after.Pick!.Number }.Distinct().Count());
    }
}
