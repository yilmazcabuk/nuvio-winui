using System.Net;
using Nuvio.Application.Accounts;
using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    private const string ProgressUrl = Server + "/v1/sync/profiles/1/watch-progress";
    private const string WatchedUrl = Server + "/v1/sync/profiles/1/watched";
    private const string NativeProgress = """
        {"progress_key":"vendor:A/B#?%","content_id":"show","content_type":"series","video_id":"Id:7",
         "season":1,"episode":7,"position":2400,"duration":180000,"last_watched":1740000000001}
        """;
    private const string NativeWatched = """
        {"content_id":"film","content_type":"film","title":"Eclipse","season":null,"episode":null,"watched_at":20250220091235}
        """;
    private static readonly ProgressEntry ProgressRow = new(
        "vendor:A/B#?%", "show", "series", "Id:7", 1, 7, 2400, 180000, 1740000000001);
    private static readonly WatchedItem WatchedRow = new("film", "film", "Eclipse", null, null, 20250220091235);

    [Fact]
    public async Task HistoryOverviewSeparatesResourceCursorsAndMatchesTheSelectedProfile()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply("""
            {"profiles":[{"profile_index":2,"watch_progress_event_id":300,"watched_items_event_id":400},
                {"profile_index":1,"library_event_id":50,"watch_progress_event_id":65,"watched_items_event_id":100}]}
            """);
        Assert.Equal(new HistoryCursors(65, 100), await profile.GetHistoryCursorsAsync(1, default));
        Assert.Equal(new Call("GET", Server + "/v1/sync/overview", "Bearer access", null), handler.Calls[^1]);
        handler.Reply($$"""{"entries":[{{NativeProgress}}],"cursor":65}""");
        handler.Reply(Profiles);
        var progress = await profile.ProgressSnapshotAsync(1, default);
        Assert.Equal(65, progress.Cursor);
        Assert.Equal(ProgressRow, Assert.Single(progress.Items));
        Assert.Equal(new Call("GET", ProgressUrl, "Bearer access", null), handler.Calls[^2]);
        handler.Reply($$"""{"items":[{{NativeWatched}}],"cursor":100}""");
        handler.Reply(Profiles);
        var watched = await profile.WatchedSnapshotAsync(1, default);
        Assert.Equal(100, watched.Cursor);
        Assert.Equal(WatchedRow, Assert.Single(watched.Items));
        Assert.Equal(new Call("GET", WatchedUrl, "Bearer access", null), handler.Calls[^2]);
    }

    [Fact]
    public async Task HistoryPagesDecodeDistinctEnvelopesAndOpaqueDeleteTombstones()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        var deleted = NativeProgress.Replace("2400", "0").Replace("180000", "0").Replace("1740000000001", "0");
        handler.Reply($$"""
            {"events":[{"event_id":73,"operation":"upsert","entry":{{NativeProgress}}},
                       {"event_id":80,"operation":"delete","entry":{{deleted}}}],
             "has_more":true,"next_cursor":80}
            """);
        handler.Reply(Profiles);
        var progress = await profile.ProgressDeltasAsync(1, 65, 2, default);
        Assert.Equal(ProgressUrl + "/deltas?since_event_id=65&limit=2", handler.Calls[^2].Address);
        Assert.Equal(ProgressRow, progress.Events[0].Item);
        Assert.True(progress.HasMore);
        Assert.Equal(80, progress.NextCursor);
        Assert.Equal("delete", progress.Events[1].Operation);
        Assert.Equal(ProgressRow with { Position = 0, Duration = 0, LastWatched = 0 }, progress.Events[1].Item);
        handler.Reply($$"""
            {"events":[{"event_id":109,"operation":"delete","item":{{NativeWatched}}}],"has_more":false,"next_cursor":109}
            """);
        handler.Reply(Profiles);
        var watched = await profile.WatchedDeltasAsync(1, 100, 500, default);
        Assert.Equal(WatchedUrl + "/deltas?since_event_id=100&limit=500", handler.Calls[^2].Address);
        Assert.Equal(new HistoryDelta<WatchedItem>(109, "delete", WatchedRow), Assert.Single(watched.Events));
        handler.Reply("""{"events":[],"has_more":false,"next_cursor":109}""");
        Assert.Empty((await profile.WatchedDeltasAsync(1, watched.NextCursor, 1, default)).Events);
    }

    [Fact]
    public async Task CompactTombstonesRequireTheExactKeyAndCannotMasqueradeAsUpserts()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        const string page = """
            {"events":[{"event_id":9,"operation":"delete","entry":{"progress_key":"vendor:A/B#?%"}}],
             "has_more":false,"next_cursor":9}
            """;
        handler.Reply(page);
        handler.Reply(Profiles);
        var change = Assert.Single((await profile.ProgressDeltasAsync(1, 8, 10, default)).Events);
        var merge = new HistoryMerge(HistoryState.FromLocal([]), 1);
        merge.ApplyProgress(ProgressRow, false);
        merge.ApplyProgress(ProgressRow with { ProgressKey = "vendor:A/B#?%2", Episode = 8 }, false);
        merge.ApplyProgress(change.Item, change.Operation == "delete");
        var rows = merge.Finish(new(9, 0)).Rows;
        Assert.True(rows[0].Value.HistoryOnly);
        Assert.False(rows[1].Value.HistoryOnly);
        foreach (var invalid in new[] { page.Replace("delete", "upsert"), page.Replace(ProgressRow.ProgressKey, ""),
                     page.Replace(ProgressRow.ProgressKey, " vendor:A/B#?%") })
        {
            handler.Reply(invalid);
            await Assert.ThrowsAsync<AccountException>(() => profile.ProgressDeltasAsync(1, 8, 10, default));
        }
    }

    [Fact]
    public async Task InvalidHistoryCursorsAndEventsCannotAdvanceTheCache()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        const string row = """{"profile_index":1,"watch_progress_event_id":5,"watched_items_event_id":7}""";
        foreach (string rows in new[] { "", row + "," + row, row.Replace(":7", ":-1") })
        {
            handler.Reply($$"""{"profiles":[{{rows}}]}""");
            await Assert.ThrowsAsync<AccountException>(() => profile.GetHistoryCursorsAsync(1, default));
        }
        const string valid = $$"""{"event_id":11,"operation":"upsert","item":{{NativeWatched}}}""";
        foreach (var events in new[] { "null", valid + "," + valid, valid.Replace("upsert", "invalid"),
                     valid.Replace(":11", ":9"), valid.Replace(":11", ":12") })
        {
            handler.Reply($$"""{"events":[{{events}}],"has_more":false,"next_cursor":11}""");
            await Assert.ThrowsAsync<AccountException>(() => profile.WatchedDeltasAsync(1, 10, 1000, default));
        }
        handler.Reply("""{"events":[],"has_more":true,"next_cursor":10}""");
        await Assert.ThrowsAsync<AccountException>(() => profile.ProgressDeltasAsync(1, 10, 10, default));
        handler.Reply($$"""{"entries":[{{NativeProgress}},{{NativeProgress}}],"cursor":3}""");
        await Assert.ThrowsAsync<AccountException>(() => profile.ProgressSnapshotAsync(1, default));
        handler.Reply("""{"items":[null],"cursor":3}""");
        await Assert.ThrowsAsync<AccountException>(() => profile.WatchedSnapshotAsync(1, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => profile.WatchedDeltasAsync(1, -1, 1, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => profile.ProgressDeltasAsync(1, 0, 1001, default));
    }

    [Fact]
    public async Task ProgressPutSurvivesTokenRotationAndDeleteUsesOneEncodedPathSegment()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply(Profiles);
        handler.Reply("", HttpStatusCode.Unauthorized);
        RotateTo(2);
        handler.Reply("""{"applied":1,"latest_event_id":15}""");
        await profile.PushProgressAsync(1, [ProgressRow], default);
        var call = handler.Calls[^1];
        Assert.Equal(("PUT", ProgressUrl), (call.Method, call.Address));
        Assert.Equal(handler.Calls[^3] with { Auth = "Bearer access-2" }, call);
        var entry = Assert.Single(call.Data.GetProperty("entries").EnumerateArray());
        Assert.Equal(9, entry.EnumerateObject().Count());
        Assert.Equal(ProgressRow.ProgressKey, entry.GetProperty("progress_key").GetString());
        Assert.Equal(ProgressRow.VideoId, entry.GetProperty("video_id").GetString());
        Assert.Equal(ProgressRow.LastWatched, entry.GetProperty("last_watched").GetInt64());
        handler.Reply(Profiles);
        handler.Reply("", HttpStatusCode.NoContent);
        await profile.DeleteProgressAsync(1, ProgressRow.ProgressKey, default);
        Assert.Equal(new Call("DELETE", ProgressUrl + "/vendor%3AA%2FB%23%3F%25", "Bearer access-2", null),
            handler.Calls[^1]);
    }

    [Fact]
    public async Task NativeWritesRejectIdentifiersThatCouldBeReencodedAsAnotherKey()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        // Both JSON and URI encoders substitute U+FFFD for an unmatched surrogate.
        const string malformed = "id-\uD800";
        foreach (var key in new[] { malformed, "id-\uDC00", "\u00a0trimmed", "trailing\u3000", "..", "id\0" })
        {
            handler.Reply(Profiles);
            await Assert.ThrowsAsync<HistorySyncException>(() => profile.DeleteProgressAsync(1, key, default));
            handler.Reply(Profiles);
            await Assert.ThrowsAsync<HistorySyncException>(() =>
                profile.PushProgressAsync(1, [ProgressRow with { ProgressKey = key }], default));
            handler.Reply(Profiles);
            await Assert.ThrowsAsync<HistorySyncException>(() =>
                profile.DeleteWatchedAsync(1, [WatchedRow with { ContentId = key }], default));
        }
        foreach (var entry in new[] { ProgressRow with { ContentId = malformed },
                     ProgressRow with { VideoId = malformed }, ProgressRow with { ContentType = "film" } })
        {
            handler.Reply(Profiles);
            await Assert.ThrowsAsync<HistorySyncException>(() => profile.PushProgressAsync(1, [entry], default));
        }
        handler.Reply(Profiles);
        await Assert.ThrowsAsync<HistorySyncException>(() =>
            profile.PushWatchedAsync(1, [WatchedRow with { ContentType = "series" }], default));
        Assert.All(handler.Calls.Skip(4), c => Assert.Equal("GET", c.Method));

        handler.Reply(Profiles);
        handler.Reply("", HttpStatusCode.NoContent);
        await profile.DeleteProgressAsync(1, "id-\uFFFD/\U0001F30D%2F", default);
        Assert.Equal(ProgressUrl + "/id-%EF%BF%BD%2F%F0%9F%8C%8D%252F", handler.Calls[^1].Address);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WatchedWritesSendFullItemsAndAcceptUnchangedRows(bool delete)
    {
        var (_, profile) = await OpenFirstProfileAsync();
        var show = new WatchedItem("show", "tv", "Sample", 0, 2, 42);
        handler.Reply(Profiles);
        handler.Reply("""{"applied":0,"latest_event_id":70}""");
        if (delete) await profile.DeleteWatchedAsync(1, [WatchedRow, show], default);
        else await profile.PushWatchedAsync(1, [WatchedRow, show], default);
        var call = handler.Calls[^1];
        Assert.Equal(delete ? "POST" : "PUT", call.Method);
        Assert.Equal(delete ? WatchedUrl + "/delete" : WatchedUrl, call.Address);
        var items = call.Data.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal("film", items[0].GetProperty("content_type").GetString());
        Assert.Equal(WatchedRow.WatchedAt, items[0].GetProperty("watched_at").GetInt64());
        Assert.Equal("tv", items[1].GetProperty("content_type").GetString());
        Assert.Equal(0, items[1].GetProperty("season").GetInt32());
        Assert.Equal(2, items[1].GetProperty("episode").GetInt32());
    }

    [Fact]
    public async Task InvalidUploadsAndImpossibleAcknowledgementsPreservePendingHistory()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply(Profiles);
        await Assert.ThrowsAsync<HistorySyncException>(() => profile.PushProgressAsync(1, [ProgressRow, ProgressRow], default));
        handler.Reply(Profiles);
        await Assert.ThrowsAsync<HistorySyncException>(() => profile.DeleteProgressAsync(1, " key ", default));
        handler.Reply(Profiles);
        await Assert.ThrowsAsync<HistorySyncException>(() =>
            profile.PushWatchedAsync(1, Enumerable.Repeat(WatchedRow, 501).ToArray(), default));
        Assert.All(handler.Calls.Skip(4), c => Assert.Equal("GET", c.Method));
        handler.Reply(Profiles);
        handler.Reply("""{"applied":0,"latest_event_id":10}""");
        await Assert.ThrowsAsync<HistorySyncException>(() => profile.PushProgressAsync(1, [ProgressRow], default));
        handler.Reply(Profiles);
        handler.Reply("""{"applied":2,"latest_event_id":10}""");
        await Assert.ThrowsAsync<HistorySyncException>(() => profile.DeleteWatchedAsync(1, [WatchedRow], default));
        handler.Reply(Profiles);
        handler.Reply("", HttpStatusCode.RequestEntityTooLarge);
        await Assert.ThrowsAsync<HistoryBatchTooLargeException>(() => profile.PushWatchedAsync(1, [WatchedRow], default));
    }

    [Fact]
    public async Task HistoryOwnershipIsVerifiedBeforeWritesAndBeforeReturningServerData()
    {
        var (session, profile) = await OpenFirstProfileAsync();
        await Assert.ThrowsAsync<AccountException>(() => profile.GetHistoryCursorsAsync(2, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => profile.DeleteWatchedAsync(1, [WatchedRow], new(true)));
        Assert.Equal(4, handler.Calls.Count);
        handler.Reply(Profiles.Replace("profile-1", "replacement"));
        await Assert.ThrowsAsync<AccountException>(() => profile.PushProgressAsync(1, [ProgressRow], default));
        Assert.DoesNotContain(handler.Calls, call => call.Method == "PUT");
        (session, profile) = await OpenFirstProfileAsync();
        handler.Reply("""{"entries":[],"cursor":2}""");
        handler.Reply(Profiles.Replace("\"pin_enabled\":false", "\"pin_enabled\":true"));
        await Assert.ThrowsAsync<AccountException>(() => profile.ProgressSnapshotAsync(1, default));
        handler.Reply(Profiles);
        await accounts.ProfilesAsync(session);
        await Assert.ThrowsAsync<AccountException>(() => profile.WatchedSnapshotAsync(1, default));
    }
}
