using System.Net;
using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    private async Task<(IAccountSession Session, UnlockedProfile Unlocked)> OpenFirstProfileAsync()
    {
        var session = await SignIn();
        handler.Reply(Profiles);
        var profile = (await accounts.ProfilesAsync(session))[0];
        handler.Reply(Profiles);
        return (session, await accounts.UnlockAsync(session, profile, null));
    }

    [Fact]
    public async Task OnlyTheCurrentUnlockedSlotCanUseTheLibrary()
    {
        var (session, profile) = await OpenFirstProfileAsync();
        await Assert.ThrowsAsync<AccountException>(() => profile.DeleteAsync(2, "movie", default));
        Assert.Equal(4, handler.Calls.Count);
        handler.Reply(Profiles);
        var refreshed = await accounts.ProfilesAsync(session);
        await Assert.ThrowsAsync<AccountException>(() => profile.SnapshotAsync(1, default));
        handler.Reply(Profiles);
        var next = await accounts.UnlockAsync(session, refreshed[0], null);
        handler.Reply("", HttpStatusCode.NoContent);
        await accounts.LogoutAsync(session);
        await Assert.ThrowsAsync<AccountException>(() => next.GetCursorAsync(1, default));
        Assert.Equal(7, handler.Calls.Count);
    }

    [Fact]
    public async Task UnpagedSnapshotsUseASeparateBoundedResponseLimit()
    {
        client.MaxResponseContentBufferSize = 1024;
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply(Library.Replace("A journey", new string('z', 4096)));
        handler.Reply(Profiles);
        var snapshot = await profile.SnapshotAsync(1, default);
        Assert.Equal(4096, Assert.Single(snapshot.Items).Description?.Length);
        Assert.Equal(1024, client.MaxResponseContentBufferSize);

        handler.Reply(Library);
        handler.Replies.Peek().Content.Headers.ContentLength = 64L * 1024 * 1024 + 1;
        await Assert.ThrowsAsync<AccountException>(() => profile.SnapshotAsync(1, default));
    }

    [Fact]
    public async Task NativeLibraryUsesOnlyItsResourceCursor()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply("""
            {"profiles":[{"profile_index":2,"library_event_id":997},
                {"profile_index":1,"library_event_id":24,"watch_progress_event_id":400}]}
            """);
        Assert.Equal(24, await profile.GetCursorAsync(1, default));
        handler.Reply(Library);
        handler.Reply(Profiles);
        var snapshot = await profile.SnapshotAsync(1, default);
        handler.Reply("""
            {"events":[{"event_id":29,"operation":"delete","item":{"content_id":"film-1","content_type":"movie","name":""}}],
             "has_more":false,"next_cursor":29}
            """);
        handler.Reply(Profiles);
        var page = await profile.DeltasAsync(1, snapshot.Cursor, 500, default);
        Assert.Equal(Server + "/v1/sync/overview", handler.Calls[4].Address);
        Assert.Equal(Server + "/v1/sync/profiles/1/library/deltas?since_event_id=24&limit=500", handler.Calls[^2].Address);
        var delta = Assert.Single(page.Events);
        Assert.Equal(29, page.NextCursor);
        Assert.Equal("delete", delta.Operation);
        Assert.Equal(Assert.Single(snapshot.Items).ContentId, delta.Item.ContentId);
    }

    [Fact]
    public async Task RetriedPutRetainsTheBodyWhileDeleteEncodesOpaqueIds()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        const string id = "movie/#?%:ß";
        var movie = new LibraryTitle(id, "movie", "Eclipse") { Runtime = "75", Logo = "https://art.test/logo.png", AddedAt = 20 };
        handler.Reply(Profiles);
        handler.Reply("", HttpStatusCode.Unauthorized);
        handler.Reply(Tokens.Replace("\"access\"", "\"new-token\""));
        handler.Reply("""{"applied":1,"latest_event_id":25}""");
        await profile.PushAsync(1, [movie], default);
        var put = handler.Calls[^1];
        Assert.Equal("PUT", put.Method);
        Assert.Equal(handler.Calls[^3] with { Auth = "Bearer new-token" }, put);
        var sent = put.Data.GetProperty("items")[0];
        Assert.Equal(id, sent.GetProperty("content_id").GetString());
        Assert.False(sent.TryGetProperty("runtime", out _));
        Assert.False(sent.TryGetProperty("logo", out _));
        handler.Reply(Profiles);
        handler.Reply("", HttpStatusCode.NoContent);
        await profile.DeleteAsync(1, id, default);
        Assert.Equal(new Call("DELETE", Server + "/v1/sync/profiles/1/library/movie%2F%23%3F%25%3A%C3%9F",
            "Bearer new-token", null), handler.Calls[^1]);
    }

    [Fact]
    public async Task ANewPinWhileThePickerIsOpenPreventsLocalAccess()
    {
        var session = await SignIn();
        handler.Reply(Profiles);
        var selected = (await accounts.ProfilesAsync(session))[0];
        handler.Reply(Profiles.Replace("\"pin_enabled\":false", "\"pin_enabled\":true"));
        await Assert.ThrowsAsync<AccountException>(() => accounts.UnlockAsync(session, selected, null));
        Assert.DoesNotContain(handler.Calls, call => call.Address.Contains("/sync/"));
    }

    [Fact]
    public async Task NeverCacheARemoteReadAfterItsSlotHasChanged()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply(Library);
        handler.Reply(Profiles.Replace("profile-1", "another-id"));
        await Assert.ThrowsAsync<AccountException>(() => profile.SnapshotAsync(1, default));
        (_, profile) = await OpenFirstProfileAsync();
        handler.Reply("""
            {"events":[{"event_id":29,"operation":"delete","item":{"content_id":"film-1","content_type":"movie","name":""}}],
             "has_more":false,"next_cursor":29}
            """);
        handler.Reply(Profiles.Replace("\"pin_enabled\":false", "\"pin_enabled\":true"));
        await Assert.ThrowsAsync<AccountException>(() => profile.DeltasAsync(1, 24, 500, default));
    }

    [Fact]
    public async Task AReusedProfileSlotNeverReceivesThePreviousOwnersQueuedChanges()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply(Profiles.Replace("profile-1", "another-id"));
        await Assert.ThrowsAsync<AccountException>(() => profile.DeleteAsync(1, "movie", default));
        Assert.DoesNotContain(handler.Calls, call => call.Method == "DELETE");
        (_, profile) = await OpenFirstProfileAsync();
        handler.Calls.Clear();
        handler.Reply(Profiles.Replace("\"pin_enabled\":false", "\"pin_enabled\":true"));
        await Assert.ThrowsAsync<AccountException>(() =>
            profile.PushAsync(1, [new LibraryTitle("movie", "movie", "Example")], default));
        Assert.Equal("GET", Assert.Single(handler.Calls).Method);
    }

    [Fact]
    public async Task OversizedLibraryUploadSignalsThatASmallerBatchCanBeRetried()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply(Profiles);
        handler.Reply("", HttpStatusCode.RequestEntityTooLarge);
        await Assert.ThrowsAsync<LibraryBatchTooLargeException>(() =>
            profile.PushAsync(1, [new LibraryTitle("movie", "movie", "Example")], default));
    }

    [Fact]
    public async Task PartialAcknowledgementOrUnsafeRemovalFailsWithoutDeletingAnotherTitle()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply(Profiles);
        handler.Reply("""{"applied":0,"latest_event_id":25}""");
        await Assert.ThrowsAsync<LibrarySyncException>(() =>
            profile.PushAsync(1, [new LibraryTitle("movie", "movie", "Example")], default));
        foreach (var id in new[] { "movie ", " movie", ".", ".." })
        {
            handler.Reply(Profiles);
            await Assert.ThrowsAsync<LibrarySyncException>(() => profile.DeleteAsync(1, id, default));
        }
        Assert.DoesNotContain(handler.Calls, call => call.Method == "DELETE");
    }
}
