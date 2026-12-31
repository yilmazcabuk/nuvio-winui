using System.Net;
using Nuvio.Application.Party;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    private const string RoomPath = "/v1/party/11111111-1111-1111-1111-111111111111";
    private const string RoomPreview = """
        {"media":{"type":"movie","meta_type":"movie","meta_id":"tt123","title":"Film"},
         "host":{"id":"22222222-2222-2222-2222-222222222222","display_name":"Host"},"members":1,"max_members":6}
        """;

    // The Kotlin serializer omits explicit nulls. In particular a new playback has no member_id.
    private const string RoomSnapshot = """
        {"party":{"id":"11111111-1111-1111-1111-111111111111","code":"ABC234",
         "host_member_id":"22222222-2222-2222-2222-222222222222","host_only":false,"max_members":6,
         "media":{"type":"movie","meta_type":"movie","meta_id":"tt123","title":"Film"},
         "playback":{"seq":3,"paused":true,"position_ms":42000,"at":1890000000000,"media_key":"movie|tt123||"}},
         "members":[{"id":"22222222-2222-2222-2222-222222222222","display_name":"Host"},
                    {"id":"33333333-3333-3333-3333-333333333333","display_name":"Alex"}],
         "member_id":"33333333-3333-3333-3333-333333333333","server_time_ms":1890000000000}
        """;

    private async Task<PartySession> OpenPartyCompanionAsync(string profiles = Profiles)
    {
        handler.Reply(Discovery.Replace("\"capabilities\":{", "\"capabilities\":{\"watch_party\":true,\"voice_chat\":true,"));
        handler.Reply(Tokens);
        var signed = await accounts.LoginAsync(Server, "guest@example.invalid", "fixture", false);
        handler.Reply(profiles);
        var first = (await accounts.ProfilesAsync(signed))[0];
        handler.Reply(profiles);
        var profile = await accounts.UnlockAsync(signed, first, null);
        return profile.CreateParty(TimeProvider.System)!.Open();
    }

    private async Task<PartySession> JoinNativePartyAsync()
    {
        var profiles = Profiles.Replace("\"#110055\"", "\"#110055\",\"avatar_url\":\"https://private.invalid/me.jpg\"");
        var companion = await OpenPartyCompanionAsync(profiles);
        handler.Reply(profiles);
        handler.Reply(RoomPreview);
        handler.Reply(RoomSnapshot);
        await companion.JoinAsync("abc 234");
        Assert.Null(handler.Calls[^2].Auth);
        Assert.Equal(Server + "/v1/party/preview/ABC234", handler.Calls[^2].Address);
        Assert.Equal("Bearer access", handler.Calls[^1].Auth);
        var identity = handler.Calls[^1].Data.GetProperty("identity");
        Assert.Equal(1, identity.GetProperty("profile_index").GetInt32());
        Assert.Equal("#110055", identity.GetProperty("avatar_color").GetString());
        Assert.False(identity.TryGetProperty("avatar_url", out _));
        Assert.Equal(42000, companion.Snapshot!.Party!.Playback!.PositionMs);
        return companion;
    }

    [Fact]
    public async Task PartyPreviewNormalizesCodeAndNeverClaimsASeatEvenWhenFull()
    {
        await using var companion = await OpenPartyCompanionAsync();
        var full = RoomPreview.Replace("\"max_members\":6", """
            "max_members":1,"participants":[{"id":"22222222-2222-2222-2222-222222222222",
            "display_name":"Host","avatar_color":"#110055"}]
            """);
        handler.Reply(Profiles);
        handler.Reply(full);
        var preview = await companion.PreviewAsync(" abc-234 ");
        Assert.Equal("ABC234", preview.Code);
        Assert.DoesNotContain(preview.Code, preview.ToString());
        Assert.Equal("movie|tt123||", preview.Media!.Key);
        Assert.Equal("Host", preview.Host!.DisplayName);
        Assert.Equal("#110055", Assert.Single(preview.Participants!).AvatarColor);
        Assert.Equal(preview.Members, preview.MaxMembers);
        Assert.False(companion.Connected);
        Assert.Null(companion.Snapshot);
        handler.Reply(Profiles);
        handler.Reply(full);
        await Assert.ThrowsAsync<PartyException>(() => companion.JoinAsync(preview));
        Assert.Equal(2, handler.Calls.Count(call => call.Address == Server + "/v1/party/preview/ABC234"));
        Assert.DoesNotContain(handler.Calls, call => call.Address == Server + "/v1/party/join");
    }

    [Theory]
    [InlineData("tt123", "../video")]
    [InlineData("tt123", "https://host.invalid/secret")]
    [InlineData("tt123", "..")]
    [InlineData("movie", "series")]
    [InlineData("\"members\":1", "\"members\":7")]
    public async Task PartyPreviewRejectsInvalidCatalogCoordinatesAndOccupancy(string before, string after)
    {
        await using var companion = await OpenPartyCompanionAsync();
        handler.Reply(Profiles);
        handler.Reply(RoomPreview.Replace(before, after));
        await Assert.ThrowsAsync<PartyException>(() => companion.PreviewAsync("ABC234"));
        Assert.Null(companion.Snapshot);
        Assert.Equal(Server + "/v1/party/preview/ABC234", handler.Calls[^1].Address);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartyRejectsAChangedInvitationAndReleasesALateSeat(bool changedAfterCheck)
    {
        await using var companion = await OpenPartyCompanionAsync();
        handler.Reply(Profiles);
        handler.Reply(RoomPreview);
        var preview = await companion.PreviewAsync("abc234");
        handler.Reply(Profiles);
        handler.Reply(changedAfterCheck ? RoomPreview : RoomPreview.Replace("tt123", "tt456"));
        if (changedAfterCheck)
        {
            handler.Reply(RoomSnapshot.Replace("tt123", "tt456"));
            handler.Reply("""{"ok":true}""");
        }
        await Assert.ThrowsAsync<PartyException>(() => companion.JoinAsync(preview));
        Assert.Null(companion.Snapshot);
        Assert.False(companion.Connected);
        Assert.Equal(Server + (changedAfterCheck ? RoomPath + "/leave" : "/v1/party/preview/ABC234"), handler.Calls[^1].Address);
    }

    [Fact]
    public async Task PartyCompanionRejoinsSameSeatAfterOutageAndDropsRevokedPermission()
    {
        await using var companion = await JoinNativePartyAsync();
        Assert.True(companion.CanControl);
        Assert.False(companion.VoiceAvailable); // No audio factory in this fixture.
        var identity = handler.Calls[^1].Data.GetProperty("identity").GetProperty("device_id").GetString();
        handler.Reply("{}", HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<PartyException>(companion.RefreshAsync);
        Assert.False(companion.Connected);
        handler.Reply(RoomSnapshot.Replace("\"host_only\":false", "\"host_only\":true").Replace("\"seq\":3", "\"seq\":1"));
        handler.Reply("""{"messages":[]}""");
        await companion.RefreshAsync();
        Assert.True(companion.Connected);
        Assert.False(companion.CanControl);
        Assert.Equal(3, companion.Snapshot!.Party!.Playback!.Seq);
        Assert.Equal(Server + RoomPath + "/heartbeat", handler.Calls[^2].Address);
        Assert.Equal(identity, handler.Calls[^2].Data.GetProperty("device_id").GetString());
        var calls = handler.Calls.Count;
        await Assert.ThrowsAsync<PartyException>(() => companion.PlaybackAsync(true));
        await Assert.ThrowsAsync<PartyException>(() => companion.RemoveAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<PartyException>(() => companion.LeaveAsync(end: true));
        Assert.Equal(calls, handler.Calls.Count);

        handler.Reply("{}", HttpStatusCode.Forbidden);
        Assert.True((await Assert.ThrowsAsync<PartyException>(companion.RefreshAsync)).Closed);
        Assert.Null(companion.Snapshot);
        Assert.Empty(companion.Chat);
    }

    [Fact]
    public async Task PartyTreatsChatOutageSeparatelyFromRevocation()
    {
        await using var companion = await JoinNativePartyAsync();
        handler.Reply(RoomSnapshot);
        handler.Reply("{}", HttpStatusCode.ServiceUnavailable);
        await companion.RefreshAsync();
        Assert.True(companion.ChatUnavailable);
        Assert.True(companion.CanControl);
        handler.Reply("{}", HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<PartyException>(() => companion.SendAsync("Hi"));
        Assert.True(companion.CanControl);
        handler.Reply("{}", HttpStatusCode.Forbidden);
        Assert.True((await Assert.ThrowsAsync<PartyException>(() => companion.SendAsync("Hi"))).Closed);
        Assert.Null(companion.Snapshot);
    }

    [Fact]
    public async Task PartyHeartbeatSettlesConflictingLegacySequencesRegardlessOfWriter()
    {
        await using var companion = await JoinNativePartyAsync();
        handler.Reply(RoomSnapshot.Replace("42000", "85000"));
        handler.Reply("""{"messages":[]}""");
        await companion.RefreshAsync();
        Assert.Equal(85000, companion.Snapshot!.Party!.Playback!.PositionMs);
        handler.Reply(RoomSnapshot);
        await companion.LeaveAsync();
    }

    [Fact]
    public async Task PartyChatRetriesOneClientIdUntilAcknowledgmentWithoutSkippingOtherAuthors()
    {
        await using var companion = await JoinNativePartyAsync();
        const string first = """
            {"id":41,"member_id":"22222222-2222-2222-2222-222222222222","name":"Host","body":"Hello","sent_at":111,"mine":false}
            """;
        const string second = """
            {"id":42,"member_id":"33333333-3333-3333-3333-333333333333","name":"Alex","body":"Hi","sent_at":112,"mine":true}
            """;
        await Assert.ThrowsAsync<PartyException>(() => companion.SendAsync(new string('x', 501)));
        handler.Reply("{}", HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<PartyException>(() => companion.SendAsync("Hi"));
        handler.Reply("{\"message\":" + second + "}");
        await companion.SendAsync("Hi");
        Assert.Equal(handler.Calls[^2].Data.GetProperty("client_id").GetString(), handler.Calls[^1].Data.GetProperty("client_id").GetString());
        handler.Reply(RoomSnapshot);
        handler.Reply("{\"messages\":[" + first + "," + second + "]}");
        await companion.RefreshAsync();
        Assert.DoesNotContain("after=", handler.Calls[^1].Address);
        Assert.Equal([41L, 42L], companion.Chat.Select(m => m.Id));
        handler.Reply(RoomSnapshot);
        handler.Reply("""{"messages":[]}""");
        await companion.RefreshAsync();
        Assert.EndsWith("&after=42", handler.Calls[^1].Address);
        handler.Reply(RoomSnapshot);
        await companion.LeaveAsync();
        Assert.Null(companion.Snapshot);
        Assert.Empty(companion.Chat);
        Assert.Equal(Server + RoomPath + "/leave", handler.Calls[^1].Address);
    }
}
