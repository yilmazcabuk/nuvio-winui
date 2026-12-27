using System.Text;
using Nuvio.Application.Migration;
using Nuvio.Application.Playback;
using Nuvio.Domain.Migration;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Migration;
using Nuvio.Infrastructure.Playback;
using Nuvio.Windows.Accounts;
using Nuvio.Windows.Migration;

namespace Nuvio.Tests.Migration;

public sealed class WatchedMigrationTests : IDisposable
{
    private const string Watched = "nuvio_watched.properties";
    private const string Progress = "nuvio_watch_progress.properties";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-watched-");
    private readonly MigrationWorkspace files = new(DpapiProtector.Protect, DpapiProtector.Unprotect, WindowsCopyGuard.VerifyInput);
    private readonly KotlinDataProtection protection = new();
    private ProfileMigration Tool => new(files, new KotlinProfileCodec(protection));
    private string Source => root.CreateSubdirectory("source").FullName;
    private string Work => Path.Combine(root.FullName, "guest");
    private string Guest => Path.Combine(Work, "profile");
    private string Output => Path.Combine(root.FullName, "returned");
    private PlaybackProgressService Playback => new(new JsonPlaybackProgressStore(Guest), TimeProvider.System);

    private async Task SaveWatchedAsync(string json, bool encrypted = false)
    {
        var value = encrypted ? @"enc\:dpapi\:v1\:" + Convert.ToBase64String(protection.Protect(Encoding.UTF8.GetBytes(json))) : json;
        await File.WriteAllTextAsync(Path.Combine(Source, Watched), "watched_1=OTHER-SLOT\r\nwatched_2=" + value + "\r\n");
    }

    private async Task CheckUnchangedAsync(string input, string output)
    {
        var path = Path.Combine(Source, input);
        Assert.Equal(await File.ReadAllBytesAsync(path), await File.ReadAllBytesAsync(Path.Combine(output, input)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyFirstPartyMovieAndEpisodeMarksProjectIntoTheGuest(bool encrypted)
    {
        await SaveWatchedAsync("""
            {"items":[{"id":"film","type":"film","name":"Feature","markedAtEpochMs":20241231010203,"trackingSourceUrl":"https://private.invalid/only"},{"id":"tv:1","type":"tv","name":"Show","season":1,"episode":2,"videoId":"episode:2","markedAtEpochMs":1234},{"id":"entire","type":"series","name":"private-only","markedAtEpochMs":5}],"providerPayloads":{"trakt":{"items":[{"id":"private-only","type":"movie","name":"Provider","markedAtEpochMs":99}]}},"deltaCursorEventId":18,"dirtyWatchedKeys":["movie:film"],"fullyWatchedSeriesKeys":["series:private-only"],"expandedSiblingKeys":["private-only"]}
            """, encrypted);
        Assert.Equal(new MigrationSummary(2, 1, 0, 2, "DEFAULT"), await Tool.ImportAsync(Source, 2, Work));
        var rows = await Playback.ListAsync(2);
        var movie = Assert.Single(rows, p => p.ProgressKey == "film");
        var timestamp = new DateTimeOffset(2024, 12, 31, 1, 2, 3, TimeSpan.Zero).ToUnixTimeMilliseconds();
        Assert.Equal(new WatchedHistory(1, timestamp), movie.Watched);
        var episode = Assert.Single(rows, p => p.ProgressKey == "tv:1_s1e2");
        Assert.Equal("episode:2", episode.Session.VideoId);
        Assert.All(rows, row =>
        {
            Assert.True(row.ManualCompletion);
            Assert.True(row.IsCompleted);
            Assert.Equal(0, row.LastPositionMs);
            Assert.Equal(0, row.DurationMs);
            Assert.Equal(0, row.ResumePosition(0));
            Assert.Null(row.ProgressPercent);
        });
        var data = await File.ReadAllTextAsync(Path.Combine(Guest, "playback-2.json"));
        Assert.DoesNotContain("private", data);
        Assert.DoesNotContain("OTHER-SLOT", data);
        Assert.DoesNotContain("dirtyWatchedKeys", data);
        Assert.DoesNotContain("deltaCursorEventId", data);
        await Tool.ExportAsync(Work, Output);
        await CheckUnchangedAsync(Watched, Output);
        var restored = Path.Combine(root.FullName, "original");
        await Tool.RollbackAsync(Work, restored);
        await CheckUnchangedAsync(Watched, restored);
    }

    [Theory]
    [InlineData(999, false, false)]
    [InlineData(1000, false, true)]
    [InlineData(1100, false, true)]
    [InlineData(1100, true, true)]
    public async Task IndependentMarksNeverDoubleCountOrOverwriteAnUneditedCheckpoint(long stamp, bool complete, bool expected)
    {
        await SaveWatchedAsync($$"""
            {"items":[{"id":"a","type":"movie","name":"Older name","videoId":"different-id","markedAtEpochMs":{{stamp}}}]}
            """);
        await File.WriteAllTextAsync(Path.Combine(Source, Progress), $$"""
            watch_progress_2={"entries":[{"contentType":"movie","parentMetaType":"movie","parentMetaId":"a","videoId":"original-id","title":"Feature","progressKey":"  opaque  ","lastPositionMs":30000,"durationMs":180000,"lastUpdatedEpochMs":1000,"isCompleted":{{complete.ToString().ToLowerInvariant()}}}]}
            """);
        await Tool.ImportAsync(Source, 2, Work);
        var row = Assert.Single(await Playback.ListAsync(2));
        Assert.Equal(new WatchedHistory(1, stamp), row.Watched);
        Assert.Equal("original-id", row.Session.VideoId);
        Assert.Equal("Feature", row.Session.Title);
        Assert.Equal("  opaque  ", row.ProgressKey);
        Assert.Equal(30_000, row.LastPositionMs);
        Assert.Equal(expected, row.IsCompleted);
        Assert.Equal(expected ? 0 : 30_000, row.ResumePosition(0));
        await Tool.ExportAsync(Work, Output);
        await CheckUnchangedAsync(Watched, Output);
        await CheckUnchangedAsync(Progress, Output);

        // A real replay is a progress change. It can be returned without rewriting the independent mark.
        await Playback.RecordAsync(row.Session, 50_000, 180_000);
        var replay = Path.Combine(root.FullName, "replay");
        await Tool.ExportAsync(Work, replay);
        await CheckUnchangedAsync(Watched, replay);
        var reimported = Path.Combine(root.FullName, "reimported");
        await Tool.ImportAsync(replay, 2, reimported);
        var updated = Assert.Single((await files.ReadGuestAsync(reimported, 2, default)).Progress);
        Assert.Equal(50_000, updated.ResumePosition(0));
        Assert.Equal(row.Watched, updated.Watched);
    }

    [Theory]
    [InlineData(999)]
    [InlineData(1100)]
    public async Task RemovingAnIndependentMarkCannotReturnAContradictoryCheckpoint(long stamp)
    {
        await SaveWatchedAsync($$"""
            {"items":[{"id":"film","type":"movie","name":"Feature","markedAtEpochMs":{{stamp}}}]}
            """);
        await File.WriteAllTextAsync(Path.Combine(Source, Progress), """
            watch_progress_2={"entries":[{"contentType":"movie","parentMetaType":"movie","parentMetaId":"film","videoId":"film","title":"Feature","lastPositionMs":30000,"durationMs":180000,"lastUpdatedEpochMs":1000}]}
            """);
        await Tool.ImportAsync(Source, 2, Work);
        var row = Assert.Single(await Playback.ListAsync(2));
        await Playback.MarkWatchedAsync(row.Session, false);
        await Assert.ThrowsAsync<MigrationException>(() => Tool.ExportAsync(Work, Output));
        Assert.False(Directory.Exists(Output));
        await Tool.RollbackAsync(Work, Output);
        await CheckUnchangedAsync(Progress, Output);
        await CheckUnchangedAsync(Watched, Output);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnsupportedWatchedOnlyEditsFailWithRollbackStillAvailable(bool clear)
    {
        await SaveWatchedAsync("""{"items":[{"id":"a","type":"movie","name":"Feature","markedAtEpochMs":42}]}""");
        await Tool.ImportAsync(Source, 2, Work);
        var row = Assert.Single(await Playback.ListAsync(2));
        if (clear) await Playback.MarkWatchedAsync(row.Session, false);
        else await Playback.RecordAsync(row.Session, 50_000, 180_000);
        var error = await Assert.ThrowsAsync<MigrationException>(() => Tool.ExportAsync(Work, Output));
        Assert.Contains("watched-only", error.Message);
        Assert.False(Directory.Exists(Output));
        await Tool.RollbackAsync(Work, Output);
        await CheckUnchangedAsync(Watched, Output);
    }

    [Theory]
    [InlineData("""{"id":"a","type":"movie","name":"x","markedAtEpochMs":1},{"id":"a","type":"film","name":"x","markedAtEpochMs":2}""")]
    [InlineData("""{"id":"a_s1e2","type":"movie","name":"x","markedAtEpochMs":1},{"id":"a","type":"tv","name":"x","season":1,"episode":2,"markedAtEpochMs":2}""")]
    [InlineData("""{"id":"a","type":"show","season":1,"name":"x","markedAtEpochMs":1}""")]
    [InlineData("""{"id":"a","type":"movie","name":"x","videoId":"https://private.invalid","markedAtEpochMs":1}""")]
    [InlineData("""{"id":"a","type":"movie","name":"x","markedAtEpochMs":-1}""")]
    public async Task AmbiguousOrUnsafeMarksDoNotCreateAWorkspace(string items)
    {
        await SaveWatchedAsync("{\"items\":[" + items + "]}");
        var error = await Assert.ThrowsAsync<MigrationException>(() => Tool.ImportAsync(Source, 2, Work));
        Assert.DoesNotContain("private", error.ToString());
        Assert.False(Directory.Exists(Work));
    }

    public void Dispose() => root.Delete(recursive: true);
}
