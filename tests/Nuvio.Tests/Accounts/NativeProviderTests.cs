using System.Net;
using System.Text.Json;
using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Application.Settings;
using Nuvio.Domain.Streams;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Settings;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    private const string PublicAddon = """[{"url":"https://fixture.invalid/manifest.json","enabled":true}]""";
    private const string PluginRepo = """
        [{"name":"hidden-name","url":"https://plugins.invalid/private/repository.json","enabled":true,"repo_type":"nuvio","sort_order":2}]
        """;

    [Fact]
    public async Task ServerResolvesPrimaryInheritanceUsingTheSelectedSlot()
    {
        var session = await SignIn();
        var inherited = Profiles.Replace("\"pin_enabled\":true",
            "\"pin_enabled\":true,\"uses_primary_addons\":true,\"uses_primary_plugins\":true");
        handler.Reply(inherited);
        var second = (await accounts.ProfilesAsync(session))[1];
        Assert.True(second.UsesPrimaryAddons && second.UsesPrimaryPlugins);
        handler.Reply("""{"unlocked":true,"retry_after_seconds":0}""");
        handler.Reply(inherited);
        var providers = new ProfileProviders(await accounts.UnlockAsync(session, second, "1234"));
        handler.Calls.Clear();
        handler.Reply("""
            [{"url":"https://addons.invalid/hidden/manifest.json","name":"private","enabled":true,"sort_order":20},
             {"url":"http://127.0.0.1:8765","enabled":true,"sort_order":5},
             {"url":"https://addons.invalid/hidden","sort_order":21},
             {"url":"https://addons.invalid/alternate/","sort_order":22},
             {"url":"https://disabled.invalid","enabled":false}]
            """);
        handler.Reply(inherited);
        handler.Reply(PluginRepo);
        handler.Reply(inherited);
        Assert.True(await providers.SyncAsync(ProviderList.Addons));
        Assert.True(await providers.SyncAsync(ProviderList.Plugins));
        Assert.Equal(["http://127.0.0.1:8765", "https://addons.invalid", "https://addons.invalid (2)"],
            providers.Addons.Select(item => item.Label));
        var plugin = Assert.Single(providers.Repositories);
        Assert.Equal("https://plugins.invalid", plugin.ToString());
        Assert.Throws<AccountException>(() => providers.ResolveAddon(plugin));
        Assert.Contains("private", providers.ResolveRepository(plugin));
        Assert.Throws<AccountException>(() => providers.ResolveRepository(new ProviderChoice(plugin.Label)));
        Assert.Throws<AccountException>(() => providers.ResolveRepository(providers.Addons[0]));
        Assert.Throws<AccountException>(() => providers.ResolveAddon(new ProviderChoice(providers.Addons[0].Label)));
        Assert.Equal("http://127.0.0.1:8765/manifest.json", providers.ResolveAddon(providers.Addons[0]));
        Assert.Equal("https://addons.invalid/hidden/manifest.json", providers.ResolveAddon(providers.Addons[1]));
        Assert.DoesNotContain("hidden", JsonSerializer.Serialize(providers.Addons));
        Assert.DoesNotContain("private", JsonSerializer.Serialize(providers.Repositories));

        var calls = handler.Calls;
        Assert.Equal([Server + "/v1/sync/profiles/2/addons", Server + "/v1/profiles",
            Server + "/v1/sync/profiles/2/plugins", Server + "/v1/profiles"], calls.Select(call => call.Address));
        Assert.All(calls, call =>
        {
            Assert.Equal("GET", call.Method);
            Assert.Equal("Bearer access", call.Auth);
            Assert.Null(call.Body);
            Assert.Null(call.ApiKey);
        });
    }

    [Fact]
    public async Task UntrustedOptionsCannotSupplyCredentialsScriptsOrInsecureDestinations()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        var providers = new ProfileProviders(profile);
        string[] urls = [
            "https://name:password@fixture.invalid", "https://@fixture.invalid",
            "https://fixture.invalid/manifest.json?key=private", "https://fixture.invalid/#ignore",
            "https://fixture.invalid/manifest.json|Authorization=private", "http://evil.invalid",
            "http://localhost.evil.invalid", "http://192.168.1.3", "https://192.168.1.3",
            "https://intranet", "https://internal.local", "file:///c:/test", "javascript:alert(1)",
            "https://fixture.invalid/" + new string('x', 8192), "https://name\\@fixture.invalid",
            "http://localhost:9090/test", "http://[::1]:7070/manifest.json", "https://public.invalid"
        ];
        handler.Reply(JsonSerializer.Serialize(urls.Select(url => new { url })));
        handler.Reply(Profiles);
        await providers.SyncAsync(ProviderList.Addons);
        Assert.Equal(["http://localhost:9090", "http://[::1]:7070", "https://public.invalid"],
            providers.Addons.Select(choice => choice.Label));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("""[{"url":"https://example.invalid","enabled":"false"}]""")]
    [InlineData("""[{"url":"https://example.invalid","sort_order":"last"}]""")]
    [InlineData("""[{"url":"https://example.invalid","enabled":false,"enabled":true}]""")]
    [InlineData(null)]
    public async Task InvalidListsAreBoundedAndRetirePreviousChoices(string? payload)
    {
        var (_, profile) = await OpenFirstProfileAsync();
        var providers = new ProfileProviders(profile);
        handler.Reply(PublicAddon);
        handler.Reply(Profiles);
        await providers.SyncAsync(ProviderList.Addons);
        var previous = Assert.Single(providers.Addons);
        handler.Reply(payload ?? JsonSerializer.Serialize(Enumerable.Repeat(new { url = "https://example.invalid" }, 501)));
        await Assert.ThrowsAsync<AccountException>(() => providers.SyncAsync(ProviderList.Addons));
        Assert.Empty(providers.Addons);
        Assert.Throws<AccountException>(() => providers.ResolveAddon(previous));
    }

    [Fact]
    public async Task ConfirmedReassignmentInvalidatesOptionsAcrossBothLists()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        var providers = new ProfileProviders(profile);
        handler.Reply(PublicAddon);
        handler.Reply(Profiles);
        await providers.SyncAsync(ProviderList.Addons);
        var previous = Assert.Single(providers.Addons);
        handler.Reply(PluginRepo);
        handler.Reply(Profiles.Replace("profile-1", "other"));
        await Assert.ThrowsAsync<AccountException>(() => providers.SyncAsync(ProviderList.Plugins));
        Assert.Empty(providers.Addons);
        Assert.Empty(providers.Repositories);
        Assert.Throws<AccountException>(() => providers.ResolveAddon(previous));
    }

    [Fact]
    public async Task ChoicesSurviveIdenticalRefreshButNeverReplacementOrSignOut()
    {
        var (session, profile) = await OpenFirstProfileAsync();
        var providers = new ProfileProviders(profile);
        handler.Reply(PublicAddon);
        handler.Reply(Profiles);
        await providers.SyncAsync(ProviderList.Addons);
        var previous = Assert.Single(providers.Addons);
        handler.Reply(PublicAddon);
        handler.Reply(Profiles);
        Assert.False(await providers.SyncAsync(ProviderList.Addons));
        Assert.Same(previous, Assert.Single(providers.Addons));
        handler.Reply(PublicAddon.Replace("manifest.json", "alternate/manifest.json"));
        handler.Reply(Profiles);
        Assert.True(await providers.SyncAsync(ProviderList.Addons));
        Assert.Throws<AccountException>(() => providers.ResolveAddon(previous));
        var replacement = Assert.Single(providers.Addons);
        handler.Reply("", HttpStatusCode.NoContent);
        await accounts.LogoutAsync(session);
        Assert.Empty(providers.Addons);
        Assert.Throws<AccountException>(() => providers.ResolveAddon(replacement));
        await Assert.ThrowsAsync<AccountException>(() => providers.SyncAsync(ProviderList.Addons));
    }

    [Fact]
    public async Task ProfileSyncPullsPreferencesThenIndependentListsBeforeContent()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        var root = Directory.CreateTempSubdirectory("nuvio-provider-sync-");
        try
        {
            var sync = new ProfileSyncService(
                new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName), profile, 1),
                new SavedLibraryService(new ProtectedLibraryStore(root.FullName, b => b, b => b), 1, TimeProvider.System, profile),
                new HistorySyncService(new JsonHistoryStore(root.FullName), 1, profile), new ProfileProviders(profile));
            handler.Calls.Clear();
            handler.Reply("""{"settings":{}}""");
            handler.Reply(Profiles);
            handler.Reply("", HttpStatusCode.ServiceUnavailable);
            handler.Reply(PluginRepo);
            handler.Reply(Profiles);
            handler.Reply("""{"profiles":[{"profile_index":1,"library_event_id":24}]}""");
            handler.Reply(Library);
            handler.Reply(Profiles);
            handler.Reply("""{"events":[],"next_cursor":24,"has_more":false}""");
            var result = await sync.SyncAsync(ProfileResources.All & ~ProfileResources.History, true, default);
            Assert.Equal(ProfileResources.Addons, result.Failed);
            Assert.Single(sync.Providers!.Repositories);
            Assert.Empty(sync.Providers.Addons);
            Assert.Equal(["profiles/1/settings/winui", "profiles/1/addons", "profiles/1/plugins", "overview",
                    "profiles/1/library", "profiles/1/library/deltas"],
                handler.Calls.Where(c => c.Address.Contains("/sync/"))
                    .Select(c => c.Address.Split("/sync/")[1].Split('?')[0]));
            int calls = handler.Calls.Count;
            handler.Reply(PublicAddon);
            handler.Reply(Profiles);
            var retry = await sync.SyncAsync(ProfileResources.Addons, false, default);
            Assert.Equal(ProfileResources.None, retry.Failed);
            Assert.Equal(ProfileResources.Addons, retry.Changed);
            Assert.Equal(calls + 2, handler.Calls.Count);
        }
        finally { root.Delete(true); }
    }
}
