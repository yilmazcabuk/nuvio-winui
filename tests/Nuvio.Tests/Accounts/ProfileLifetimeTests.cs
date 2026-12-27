using System.Net;
using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Application.Settings;
using Nuvio.Domain.Accounts;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Settings;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    [Fact]
    public async Task ReplacedSlotFailsUnlockBeforeOpeningItsCacheAndAllowsFreshSelection()
    {
        var session = await SignIn();
        handler.Reply(Profiles);
        var stale = await accounts.ProfilesAsync(session);
        var replaced = Profiles.Replace("profile-1", "replacement");
        handler.Reply(replaced);
        var error = await Assert.ThrowsAsync<AccountException>(() => accounts.UnlockAsync(session, stale[0], null));
        Assert.True(error.ProfileRetired);
        handler.Reply(replaced);
        var fresh = await accounts.ProfilesAsync(session);
        handler.Reply(replaced);
        var access = await accounts.UnlockAsync(session, fresh[0], null);
        Assert.Equal("replacement", access.Profile.Id);
        await Assert.ThrowsAsync<AccountException>(() => accounts.UnlockAsync(session, stale[0], null));
    }

    [Fact]
    public async Task SupersededDirectoryResponseCannotReplaceTheMoreRecentSelection()
    {
        var session = await SignIn();
        handler.Reply(Profiles);
        handler.Reply(Profiles.Replace("profile-1", "new-id"));
        Task<IReadOnlyList<AccountProfile>>? latest = null;
        handler.BeforeResponse = _ =>
        {
            handler.BeforeResponse = null;
            latest = accounts.ProfilesAsync(session);
        };
        await Assert.ThrowsAsync<AccountException>(() => accounts.ProfilesAsync(session));
        var current = (await latest!.WaitAsync(TimeSpan.FromSeconds(3)))[0];
        Assert.Equal("new-id", current.Id);
        handler.Reply(Profiles.Replace("profile-1", "new-id"));
        Assert.Same(current, (await accounts.UnlockAsync(session, current, null)).Profile);
    }

    [Fact]
    public async Task AnInterruptedPinChallengeCannotSupersedeTheLaterSelection()
    {
        var session = await SignIn();
        handler.Reply(Profiles);
        var directory = await accounts.ProfilesAsync(session);
        handler.Reply("""{"unlocked":true,"retry_after_seconds":0}""");
        handler.Reply(Profiles);
        Task<UnlockedProfile>? latest = null;
        handler.BeforeResponse = _ =>
        {
            handler.BeforeResponse = null;
            latest = accounts.UnlockAsync(session, directory[0], null);
        };
        await Assert.ThrowsAsync<AccountException>(() => accounts.UnlockAsync(session, directory[1], "1234"));
        Assert.Same(directory[0], (await latest!.WaitAsync(TimeSpan.FromSeconds(3))).Profile);
    }

    [Fact]
    public async Task AFailedPinAttemptRevokesThePreviousProfileAccess()
    {
        var session = await SignIn();
        handler.Reply(Profiles);
        var directory = await accounts.ProfilesAsync(session);
        handler.Reply(Profiles);
        var previous = await accounts.UnlockAsync(session, directory[0], null);
        handler.Reply("""{"unlocked":false,"retry_after_seconds":0}""");
        await Assert.ThrowsAsync<AccountException>(() => accounts.UnlockAsync(session, directory[1], "1234"));
        await Assert.ThrowsAsync<AccountException>(() => previous.GetCursorAsync(1, default));
        Assert.EndsWith("pin/verify", handler.Calls[^1].Address);
    }

    [Fact]
    public async Task LogoutDiscardsAResultFromThePreviousAccountEvenWhenTheRequestCompletes()
    {
        var (session, profile) = await OpenFirstProfileAsync();
        handler.Reply("""{"profiles":[{"profile_index":1,"library_event_id":24}]}""");
        handler.Reply("", HttpStatusCode.NoContent);
        Task? logout = null;
        handler.BeforeResponse = _ =>
        {
            handler.BeforeResponse = null;
            logout = accounts.LogoutAsync(session);
        };
        await Assert.ThrowsAsync<AccountException>(() => profile.GetCursorAsync(1, default));
        await logout!.WaitAsync(TimeSpan.FromSeconds(3));
        var (_, fresh) = await OpenFirstProfileAsync();
        await Assert.ThrowsAsync<AccountException>(() => profile.GetCursorAsync(1, default));
        handler.Reply("""{"profiles":[{"profile_index":1,"library_event_id":35}]}""");
        Assert.Equal(35, await fresh.GetCursorAsync(1, default));
    }

    [Fact]
    public async Task AmbiguousOrUnavailableDirectoriesDoNotPermanentlyRetireAValidUnlock()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply(Profiles.Replace("profile-2", "profile-1"));
        var malformed = await Assert.ThrowsAsync<AccountException>(() => profile.DeleteAsync(1, "movie", default));
        Assert.False(malformed.ProfileRetired);
        handler.Reply("", HttpStatusCode.ServiceUnavailable);
        var transient = await Assert.ThrowsAsync<AccountException>(() => profile.DeleteAsync(1, "movie", default));
        Assert.False(transient.ProfileRetired);
        handler.Reply(Profiles);
        handler.Reply("", HttpStatusCode.NoContent);
        await profile.DeleteAsync(1, "movie", default);
        Assert.Equal("DELETE", handler.Calls[^1].Method);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyAConfirmedSlotMismatchRetiresTheEntirePass(bool replaced)
    {
        var (_, profile) = await OpenFirstProfileAsync();
        var root = Directory.CreateTempSubdirectory("nuvio-profile-lifetime-");
        try
        {
            var service = new ProfileSyncService(
                new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName), profile, 1),
                new SavedLibraryService(new ProtectedLibraryStore(root.FullName, b => b, b => b), 1, TimeProvider.System, profile),
                new HistorySyncService(new JsonHistoryStore(root.FullName), 1, profile), new ProfileProviders(profile));
            var sync = new ProfileSyncCoordinator(service, default, TimeProvider.System);
            handler.Calls.Clear();
            handler.Reply("""{"settings":{}}""");
            handler.Reply(replaced ? Profiles.Replace("profile-1", "replacement")
                : Profiles.Replace("\"pin_enabled\":false", "\"pin_enabled\":true"));
            var result = await sync.RequestAsync();
            Assert.True(result!.ProfileRetired);
            Assert.Null(await sync.RequestAsync());
            var error = await Assert.ThrowsAsync<AccountException>(() => profile.GetCursorAsync(1, default));
            Assert.True(error.ProfileRetired);
            await Assert.ThrowsAsync<AccountException>(() => profile.DeleteAsync(1, "movie", default));
            Assert.Equal(2, handler.Calls.Count);
        }
        finally { root.Delete(true); }
    }
}
