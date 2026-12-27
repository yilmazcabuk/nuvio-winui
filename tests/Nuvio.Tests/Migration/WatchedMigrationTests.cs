using System.Text;
using System.Text.Json.Nodes;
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

    private async Task<IReadOnlyList<PlaybackProgress>> ReimportAsync()
    {
        var check = Path.Combine(root.FullName, "check");
        await Tool.ImportAsync(Output, 2, check);
        return (await files.ReadGuestAsync(check, 2, default)).Progress;
    }

    private async Task CheckRollbackAsync()
    {
        var original = Path.Combine(root.FullName, "original");
        await Tool.RollbackAsync(Work, original);
        Assert.Equal(Directory.GetFiles(Source).Length, Directory.GetFiles(original).Length);
        foreach (var path in Directory.GetFiles(Source))
            await CheckUnchangedAsync(Path.GetFileName(path), original);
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
    public async Task ClearingIndependentMarkRestoresOnlyTheOriginalPartialCheckpoint(long stamp)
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
        await Tool.ExportAsync(Work, Output);
        await CheckUnchangedAsync(Progress, Output);
        var restored = Assert.Single(await ReimportAsync());
        Assert.Equal(row.MarkWatched(false, 0) with { ClearedWatch = null }, restored);
        Assert.Equal(30_000, restored.ResumePosition(0));
        await CheckRollbackAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReturningManualEditsOnlyChangesSelectedFirstPartyItems(bool encrypted)
    {
        const string original = """
            {"version":9,"items":[
              {"id":"old","type":"film","name":"Remove","poster":null,"markedAtEpochMs":52},
              {"id":"A","type":"movie","name":"Keep","markedAtEpochMs":20241231010203,"future":{"order":[2,1]}},
              {"id":"other","type":"series","name":"Group","markedAtEpochMs":71}],
             "providerPayloads":{"external":{"itemGroups":[{"id":"private","future":12}],"dirtyWatchedKeys":["private"]}},
             "fullyWatchedSeriesKeys":["series:other:-1:-1"],"expandedSiblingKeys":["series:related:-1:-1"],
             "lastSuccessfulPushEpochMs":13,"deltaCursorEventId":44,"deltaInitialized":true,
             "dirtyWatchedKeys":["movie:A:-1:-1","  opaque  "],"future":{"values":[1,2]}}
            """;
        await SaveWatchedAsync(JsonNode.Parse(original)!.ToJsonString(), encrypted);
        await File.WriteAllTextAsync(Path.Combine(Source, Progress), """
            watch_progress_1=OTHER-SLOT
            watch_progress_2={"entries":[{"contentType":"series","parentMetaType":"series","parentMetaId":"a:b","seasonNumber":2,"episodeNumber":9,"videoId":"ep:9","title":"Show","progressKey":"  opaque:9  ","lastPositionMs":30000,"durationMs":180000,"lastUpdatedEpochMs":1000,"future":{"a":1}}],"dirtyProgressKeys":["pending"],"deltaCursorEventId":102}
            """);
        await Tool.ImportAsync(Source, 2, Work);
        var rows = await Playback.ListAsync(2);
        var old = Assert.Single(rows, p => p.ProgressKey == "old");
        var episode = Assert.Single(rows, p => p.ProgressKey == "  opaque:9  ");
        await Playback.MarkWatchedAsync(old.Session, false);
        var edited = await Playback.MarkWatchedAsync(episode.Session, true);
        var newMovie = new PlaybackSession(2, "a", "clip:2", "Feature") { IsCatalog = true };
        var added = await Playback.MarkWatchedAsync(newMovie, true);

        await Tool.ExportAsync(Work, Output);
        await CheckUnchangedAsync(Progress, Output);
        var result = await ReimportAsync();
        Assert.Equal(3, result.Count);
        Assert.Contains(edited!, result);
        Assert.Contains(added!, result);
        Assert.Contains(rows.Single(p => p.ProgressKey == "A"), result);
        Assert.DoesNotContain(result, p => p.Session.ParentMetaId == "old");

        // Check the wire document independently of the guest projection, including unknown data.
        var lines = await File.ReadAllLinesAsync(Path.Combine(Output, Watched));
        Assert.Equal("watched_1=OTHER-SLOT", lines[0]);
        var value = lines[1]["watched_2=".Length..].Replace(@"\:", ":").Replace(@"\=", "=");
        if (encrypted)
        {
            const string prefix = "enc:dpapi:v1:";
            Assert.StartsWith(prefix, value);
            value = Encoding.UTF8.GetString(protection.Unprotect(Convert.FromBase64String(value[prefix.Length..])));
        }
        var expected = JsonNode.Parse(original)!;
        var items = expected["items"]!.AsArray();
        items.RemoveAt(0);
        items.Add(JsonNode.Parse($$"""
            {"id":"a:b","type":"series","name":"Show","season":2,"episode":9,"videoId":"ep:9","markedAtEpochMs":{{edited!.Watched!.LastWatchedEpochMs}}}
            """));
        items.Add(JsonNode.Parse($$"""
            {"id":"a","type":"movie","name":"Feature","season":null,"episode":null,"videoId":"clip:2","markedAtEpochMs":{{added!.Watched!.LastWatchedEpochMs}}}
            """));
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(value)));
        await CheckRollbackAsync();
    }

    [Fact]
    public async Task NewMarkCreatesOnlyTheMissingWatchedStoreWithoutAProgressEntry()
    {
        await File.WriteAllTextAsync(Path.Combine(Source, Progress), "watch_progress_2={\"entries\":[]}");
        await Tool.ImportAsync(Source, 2, Work);
        var episode = new PlaybackSession(2, "id", "ep:1", "Café 🌍", 0, 1) { IsCatalog = true };
        var mark = await Playback.MarkWatchedAsync(episode, true);
        var summary = await Tool.ExportAsync(Work, Output);
        Assert.Equal(2, summary.Stores);
        Assert.Equal(mark, Assert.Single(await ReimportAsync()));
        await CheckUnchangedAsync(Progress, Output);
        var again = Path.Combine(root.FullName, "again");
        await Tool.ExportAsync(Work, again);
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(Output, Watched)),
            await File.ReadAllBytesAsync(Path.Combine(again, Watched)));
        await CheckRollbackAsync();
    }

    [Fact]
    public async Task AReplayWithoutAnUnderlyingCheckpointStillCannotBeExported()
    {
        await SaveWatchedAsync("""{"items":[{"id":"a","type":"movie","name":"Feature","markedAtEpochMs":42}]}""");
        await Tool.ImportAsync(Source, 2, Work);
        var row = Assert.Single(await Playback.ListAsync(2));
        await Playback.RecordAsync(row.Session, 50_000, 180_000);
        var error = await Assert.ThrowsAsync<MigrationException>(() => Tool.ExportAsync(Work, Output));
        Assert.Contains("watched-only", error.Message);
        Assert.False(Directory.Exists(Output));
        await Tool.RollbackAsync(Work, Output);
        await CheckUnchangedAsync(Watched, Output);
    }

    private async Task CheckRejectedAsync()
    {
        await Assert.ThrowsAsync<MigrationException>(() => Tool.ExportAsync(Work, Output));
        Assert.False(Directory.Exists(Output));
        await CheckRollbackAsync();
    }

    [Theory]
    [InlineData("""{"items":[],"dirtyWatchedKeys":["TV:a:b:2:9"]}""")]
    [InlineData("""{"items":[],"fullyWatchedSeriesKeys":["show:a:b:-1:-1"]}""")]
    [InlineData("""{"items":[],"expandedSiblingKeys":["series:a:b:-1:-1"]}""")]
    [InlineData("""{"items":[{"id":"a:b","type":"anime","name":"All","markedAtEpochMs":20}]}""")]
    [InlineData("""{"items":[{"id":" a:b ","type":"series","name":"Alias","season":2,"episode":9,"markedAtEpochMs":10}]}""")]
    [InlineData("""{"items":[],"dirtyWatchedKeys":null}""")]
    public async Task NewMarksCannotShadowOwnershipOrActivateQueuedAliases(string payload)
    {
        await SaveWatchedAsync(payload);
        await Tool.ImportAsync(Source, 2, Work);
        var episode = new PlaybackSession(2, "a:b", "ep:9", "Show", 2, 9) { IsCatalog = true };
        await Playback.MarkWatchedAsync(episode, true);
        await CheckRejectedAsync();
    }

    [Theory]
    [InlineData("""{"items":[{"id":"a","type":"film","name":"A","markedAtEpochMs":11}],"dirtyWatchedKeys":["movie:a:-1:-1"]}""")]
    [InlineData("""{"items":[{"id":"a","type":"film","name":"A","markedAtEpochMs":11,"future":null}]}""")]
    [InlineData("""{"items":[{"id":"a","type":"film","name":"A","markedAtEpochMs":11,"trackingProviderId":"external"}]}""")]
    [InlineData("""{"items":[{"id":"a","type":"film","name":"A","markedAtEpochMs":11,"poster":"poster"}]}""")]
    public async Task UnmarkNeverDropsPrivateMetadataOrPendingChanges(string payload)
    {
        await SaveWatchedAsync(payload);
        await Tool.ImportAsync(Source, 2, Work);
        var row = Assert.Single(await Playback.ListAsync(2));
        await Playback.MarkWatchedAsync(row.Session, false);
        await CheckRejectedAsync();
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("trakt")]
    [InlineData("protected")]
    [InlineData("stale")]
    [InlineData("complete")]
    [InlineData("replayed")]
    public async Task UnrepresentableCheckpointEditsFailBeforePublication(string reason)
    {
        await SaveWatchedAsync(reason == "stale"
            ? """{"items":[{"id":"a","type":"movie","name":"A","markedAtEpochMs":9}]}"""
            : """{"items":[]}""");
        var payload = JsonNode.Parse("""
            {"entries":[{"contentType":"movie","parentMetaType":"movie","parentMetaId":"a","videoId":"a","title":"A",
             "lastPositionMs":30000,"durationMs":180000,"lastUpdatedEpochMs":10,"progressKey":"  opaque  "}]}
            """)!;
        if (reason == "pending") payload["dirtyProgressKeys"] = new JsonArray("  opaque  ");
        if (reason == "trakt") payload["entries"]![0]!["source"] = "trakt_history";
        if (reason == "complete") payload["entries"]![0]!["isCompleted"] = true;
        var json = payload.ToJsonString();
        if (reason == "protected")
            json = "enc:dpapi:v1:" + Convert.ToBase64String(protection.Protect(Encoding.UTF8.GetBytes(json)));
        await File.WriteAllTextAsync(Path.Combine(Source, Progress), "watch_progress_2=" + json);
        await Tool.ImportAsync(Source, 2, Work);
        var row = Assert.Single(await Playback.ListAsync(2));
        if (reason == "replayed") await Playback.RecordAsync(row.Session, 50_000, 180_000);
        await Playback.MarkWatchedAsync(row.Session, reason != "complete");
        await CheckRejectedAsync();
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 100)]
    [InlineData(1, 20241231010203)]
    [InlineData(1, long.MaxValue)]
    public async Task NewMarksRequireOnePlayWithAnUnambiguousStoredTimestamp(int count, long stamp)
    {
        await SaveWatchedAsync("""{"items":[]}""");
        await Tool.ImportAsync(Source, 2, Work);
        var session = new PlaybackSession(2, "a", "a", "Film") { IsCatalog = true };
        await new JsonPlaybackProgressStore(Guest).UpsertAsync(2, _ =>
            new PlaybackProgress(session, "a", 0, 0, stamp, true, Watched: new(count, stamp))
            {
                ManualCompletion = true
            }, default);
        await CheckRejectedAsync();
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
