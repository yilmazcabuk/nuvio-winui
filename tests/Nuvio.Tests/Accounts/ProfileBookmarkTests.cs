using System.Net;
using System.Text.Json;
using Nuvio.Application.Accounts;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    private const string AcceptedPin = """{"unlocked":true,"retry_after_seconds":0}""";

    private async Task SaveSelectionAsync(SavedAccount account, int index)
    {
        var service = account.Open();
        var session = await LoginAsync(service, remember: true);
        Assert.False(AccountService.RemembersProfile(session));
        handler.Reply(Profiles);
        var profiles = await service.ProfilesAsync(session);
        if (profiles[index].PinEnabled) handler.Reply(AcceptedPin);
        handler.Reply(Profiles);
        await service.UnlockAsync(session, profiles[index], "1234", rememberProfile: true);
        Assert.True(AccountService.RemembersProfile(session));
        Assert.Null(AccountService.TakeStartupProfile(session));
        await service.CloseAsync(session);
    }

    private async Task<OpenAccount> RestartAsync(AccountService service, string profiles = Profiles, int rotation = 2)
    {
        handler.Reply(Discovery);
        RotateTo(rotation);
        handler.Reply(profiles);
        return (await new AccountEntry(service).RestoreAsync(default))!;
    }

    [Fact]
    public async Task RestoredChoiceRequiresFreshPinAndIsConsumedBeforeSwitching()
    {
        using var account = new SavedAccount(client);
        await SaveSelectionAsync(account, 1);
        using (var lease = account.Store.Acquire())
        {
            var data = JsonSerializer.Deserialize<JsonElement>((await lease.ReadAsync(default))!);
            var bookmark = data.GetProperty("bookmark");
            Assert.Equal(["id", "slot"], bookmark.EnumerateObject().Select(p => p.Name).Order());
            Assert.DoesNotContain("1234", data.GetRawText());
        }
        var service = account.Open();
        var (session, directory) = await RestartAsync(service);
        Assert.Same(directory[1], AccountService.TakeStartupProfile(session));
        Assert.Null(AccountService.TakeStartupProfile(session));
        await Assert.ThrowsAsync<AccountException>(() => service.UnlockAsync(session, directory[1], null));
        handler.Reply("""{"unlocked":false,"retry_after_seconds":0}""");
        await Assert.ThrowsAsync<AccountException>(() => service.UnlockAsync(session, directory[1], "1111"));
        handler.Reply(AcceptedPin);
        handler.Reply(Profiles);
        var unlocked = await service.UnlockAsync(session, directory[1], "1234", rememberProfile: true);
        Assert.Equal(2, unlocked.Profile.ProfileIndex);

        handler.Reply(Profiles);
        await service.UnlockAsync(session, directory[0], null, rememberProfile: true);
        await Assert.ThrowsAsync<AccountException>(() => unlocked.SnapshotAsync(2, default));
        Assert.Null(AccountService.TakeStartupProfile(session));
        await service.CloseAsync(session);

        var next = account.Open();
        var restored = await RestartAsync(next, rotation: 3);
        Assert.Same(restored.Profiles[0], AccountService.TakeStartupProfile(restored.Session));
        handler.Reply(Profiles);
        await next.UnlockAsync(restored.Session, restored.Profiles[0], null, rememberProfile: false);
        await next.CloseAsync(restored.Session);
        var final = account.Open();
        var cleared = await RestartAsync(final, rotation: 4);
        Assert.False(AccountService.RemembersProfile(cleared.Session));
        Assert.Null(AccountService.TakeStartupProfile(cleared.Session));
        await final.CloseAsync(cleared.Session);
    }

    [Theory]
    [InlineData("profile-1", "different")]
    [InlineData("\"profile_index\":1", "\"profile_index\":4")]
    public async Task NoAutomaticEntryWhenEitherSlotOrOwnerChanged(string original, string replacement)
    {
        using var account = new SavedAccount(client);
        await SaveSelectionAsync(account, 0);
        var service = account.Open();
        var (session, _) = await RestartAsync(service, Profiles.Replace(original, replacement));
        Assert.Null(AccountService.TakeStartupProfile(session));
        await service.CloseAsync(session);
    }

    [Fact]
    public async Task RotationPreservesChoiceWithoutCachingThePinPolicy()
    {
        using var account = new SavedAccount(client);
        await SaveSelectionAsync(account, 0);
        var service = account.Open();
        var (session, directory) = await RestartAsync(service);
        var startup = AccountService.TakeStartupProfile(session);
        Assert.Same(directory[0], startup);
        var locked = Profiles.Replace("\"pin_enabled\":false", "\"pin_enabled\":true");
        handler.Reply("", HttpStatusCode.Unauthorized);
        RotateTo(3);
        handler.Reply(locked);
        var stale = await Assert.ThrowsAsync<AccountException>(() => service.UnlockAsync(session, startup!, null));
        Assert.True(stale.ProfileRetired);
        await service.CloseAsync(session);
        var next = account.Open();
        var fresh = await RestartAsync(next, locked, 4);
        Assert.True(AccountService.TakeStartupProfile(fresh.Session)!.PinEnabled);
        Assert.Equal("refresh-3", handler.Calls[^2].Data.GetProperty("refresh_token").GetString());
        await next.CloseAsync(fresh.Session);
    }
}
