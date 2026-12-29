using System.Net;
using Nuvio.Application.Accounts;
using Nuvio.Application.Settings;
using Nuvio.Infrastructure.Settings;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    private const string ProfileUuid = "86c9a877-9a50-4e5e-aaf1-f7de098b0901";
    private static readonly string NativeProfiles = Profiles.Replace("profile-1", ProfileUuid);
    private static string Revision(char digit) => $"\"nuvio-settings-{new string(digit, 64)}\"";

    private async Task<UnlockedProfile> OpenNativeProfileAsync()
    {
        var session = await SignIn();
        handler.Reply(NativeProfiles);
        var first = (await accounts.ProfilesAsync(session))[0];
        handler.Reply(NativeProfiles);
        return await accounts.UnlockAsync(session, first, null);
    }

    private void ReplyWithTag(string json, string tag)
    {
        var response = new HttpResponseMessage { Content = new StringContent(json) };
        response.Headers.ETag = System.Net.Http.Headers.EntityTagHeaderValue.Parse(tag);
        handler.Replies.Enqueue(response);
    }

    [Fact]
    public async Task AStaleSettingsWriteMergesTheNewVersionAndKeepsBothHeadersThroughRenewal()
    {
        var profile = await OpenNativeProfileAsync();
        var root = Directory.CreateTempSubdirectory("nuvio-sync-revision-");
        try
        {
            var settings = new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName), profile, 1);
            await settings.SaveAsync(new(RotationSeconds: 20));
            ReplyWithTag("""{"settings":{}}""", Revision('1'));
            handler.Reply(NativeProfiles);
            handler.Reply(NativeProfiles);
            handler.Reply("", HttpStatusCode.PreconditionFailed);
            ReplyWithTag(WinUISettings, Revision('a'));
            handler.Reply(NativeProfiles);
            handler.Reply(NativeProfiles);
            handler.Reply("", HttpStatusCode.Unauthorized);
            handler.Reply(Tokens.Replace("\"access\"", "\"renewed\""));
            handler.Reply("", HttpStatusCode.NoContent);

            Assert.True(await settings.SyncAsync());
            Assert.False(settings.HasPendingChanges);
            Assert.True(settings.Current.StartFullscreen);
            Assert.Equal(20, settings.Current.RotationSeconds);
            var calls = handler.Calls.Where(c => c.Address.Contains("/settings/")).ToArray();
            Assert.Equal(["GET", "PUT", "GET", "PUT", "PUT"], calls.Select(c => c.Method));
            Assert.Equal(Revision('1'), calls[1].IfMatch);
            Assert.Equal(Revision('a'), calls[3].IfMatch);
            Assert.Equal(calls[3] with { Auth = "Bearer renewed" }, calls[4]);
            Assert.Equal("future", calls[4].Data.GetProperty("settings").GetProperty("preferences")
                .GetProperty("FutureChoice").GetString());
            Assert.All(handler.Calls.Where(c => c.Method == "PUT"), c => Assert.Equal(ProfileUuid, c.ProfileId));
            Assert.All(handler.Calls.Where(c => c.Method != "PUT"), c =>
            {
                Assert.Null(c.ProfileId);
                Assert.Null(c.IfMatch);
            });
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task AnUnrelatedCacheTagKeepsTheOldServerReadbackChecks()
    {
        var profile = await OpenNativeProfileAsync();
        ReplyWithTag(WinUISettings, "\"proxy-tag\"");
        handler.Reply(NativeProfiles);
        var basis = await profile.ReadSettingsAsync(1, default);
        handler.Reply(NativeProfiles);
        handler.Reply(WinUISettings);
        ConfirmSettingsPut();
        await profile.PushSettingsAsync(1, basis, new(new(RotationSeconds: 20), []), default);
        var calls = handler.Calls.Where(c => c.Address.Contains("/settings/")).ToArray();
        Assert.Equal(["GET", "GET", "PUT", "GET"], calls.Select(c => c.Method));
        Assert.Null(calls[2].IfMatch);
    }

    [Theory]
    [InlineData("\"nuvio-settings-invalid\"")]
    [InlineData("W/\"nuvio-settings-0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\"")]
    public async Task InvalidSettingsRevisionDoesNotAllowAnUnconditionalReplacement(string tag)
    {
        var profile = await OpenNativeProfileAsync();
        ReplyWithTag(WinUISettings, tag);
        await Assert.ThrowsAsync<AccountException>(() => profile.ReadSettingsAsync(1, default));
        Assert.DoesNotContain(handler.Calls, c => c.Method == "PUT");
    }

    [Fact]
    public async Task HistoryUsesTheUnlockedUuidEvenForNoOpRetriesAndWatchedDeletes()
    {
        var profile = await OpenNativeProfileAsync();
        for (var i = 0; i < 4; i++)
        {
            handler.Reply(NativeProfiles);
            if (i == 1) handler.Reply("", HttpStatusCode.NoContent);
            else handler.Reply("""{"applied":0,"latest_event_id":10}""");
        }
        await profile.PushProgressAsync(1, [ProgressRow], default);
        await profile.DeleteProgressAsync(1, ProgressRow.ProgressKey, default);
        await profile.PushWatchedAsync(1, [WatchedRow], default);
        await profile.DeleteWatchedAsync(1, [WatchedRow], default);
        var writes = handler.Calls.Where(c => c.Address.Contains("/sync/")).ToArray();
        Assert.Equal(["PUT", "DELETE", "PUT", "POST"], writes.Select(c => c.Method));
        Assert.All(writes, c => Assert.Equal(ProfileUuid, c.ProfileId));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Conflict)]
    public async Task ServerRejectionAfterDirectoryCheckRetiresThisUnlock(HttpStatusCode status)
    {
        var profile = await OpenNativeProfileAsync();
        handler.Reply(NativeProfiles);
        handler.Reply("", status);
        var error = await Assert.ThrowsAsync<AccountException>(() => profile.DeleteAsync(1, "movie", default));
        Assert.True(error.ProfileRetired);
        Assert.Equal(ProfileUuid, handler.Calls[^1].ProfileId);
        var count = handler.Calls.Count;
        await Assert.ThrowsAsync<AccountException>(() => profile.GetHistoryCursorsAsync(1, default));
        Assert.Equal(count, handler.Calls.Count);
    }
}
