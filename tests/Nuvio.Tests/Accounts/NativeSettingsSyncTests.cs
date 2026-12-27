using System.Net;
using Nuvio.Application.Accounts;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Settings;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    private const string WinUISettings = """
        {"settings":{"version":1,"preferences":{"StartFullscreen":true,"FutureChoice":"future"},"later":{"flag":true}}}
        """;

    [Fact]
    public async Task NativeSettingsPreserveRemoteKeysWithoutSendingLocalExtensionData()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        var root = Directory.CreateTempSubdirectory("nuvio-native-settings-");
        try
        {
            var local = Path.Combine(root.FullName, "settings.json");
            await File.WriteAllTextAsync(local, """
                {"Version":1,"Settings":{"RotationSeconds":20,"ProviderToken":"local-secret",
                 "ColorTheme":"Jade","Amoled":true,"RecentSearchesEnabled":true,
                 "PreferredAudioLanguage":"es-419","PreferredSubtitleLanguage":"tr"},
                 "Private":"local-private","LocalSearches":["local-query"]}
                """);
            var settings = new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName), profile, 1);
            handler.Reply(WinUISettings);
            handler.Reply(Profiles);
            handler.Reply(Profiles);
            handler.Reply(WinUISettings);
            handler.Reply("", HttpStatusCode.NoContent);
            Assert.True(await settings.SyncAsync());
            Assert.True(settings.Current.StartFullscreen);
            Assert.Equal(20, settings.Current.RotationSeconds);
            Assert.Equal("local-query", Assert.Single(settings.RecentSearches));
            Assert.False(settings.HasPendingChanges);

            var calls = handler.Calls.Where(c => c.Address.Contains("/settings/")).ToArray();
            Assert.Equal(["GET", "GET", "PUT"], calls.Select(call => call.Method));
            Assert.All(calls, call =>
            {
                Assert.Equal(Server + "/v1/sync/profiles/1/settings/winui", call.Address);
                Assert.Equal("Bearer access", call.Auth);
            });
            var sent = calls[^1].Data.GetProperty("settings");
            Assert.Equal(1, sent.GetProperty("version").GetInt32());
            Assert.True(sent.GetProperty("later").GetProperty("flag").GetBoolean());
            var fields = sent.GetProperty("preferences");
            Assert.Equal("future", fields.GetProperty("FutureChoice").GetString());
            Assert.Equal(20, fields.GetProperty("RotationSeconds").GetInt32());
            Assert.True(fields.GetProperty("StartFullscreen").GetBoolean());
            Assert.True(fields.GetProperty("RecentSearchesEnabled").GetBoolean());
            Assert.True(fields.GetProperty("Amoled").GetBoolean());
            Assert.Equal("Jade", fields.GetProperty("ColorTheme").GetString());
            Assert.Equal("es-419", fields.GetProperty("PreferredAudioLanguage").GetString());
            Assert.Equal("tr", fields.GetProperty("PreferredSubtitleLanguage").GetString());
            Assert.DoesNotContain("local-", sent.GetRawText());
            Assert.DoesNotContain("Pending", sent.GetRawText());
            Assert.DoesNotContain("FutureChoice", await File.ReadAllTextAsync(local));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task AnEmptyWinUIProfileCanBeInitializedOnTheFirstRealEdit()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply("""{"settings":{}}""");
        handler.Reply(Profiles);
        var basis = await profile.ReadSettingsAsync(1, default);
        Assert.Null(basis.Value);
        handler.Reply(Profiles);
        handler.Reply("""{"settings":{}}""");
        handler.Reply("", HttpStatusCode.NoContent);
        await profile.PushSettingsAsync(1, basis, new(new(Filter: LibraryFilter.Unwatched), [new("show", 1, 3)]), default);
        var keys = handler.Calls[^1].Data.GetProperty("settings").GetProperty("hiddenNextUp");
        Assert.Equal("show", Assert.Single(keys.EnumerateArray()).GetProperty("ContentId").GetString());
        var fields = handler.Calls[^1].Data.GetProperty("settings").GetProperty("preferences");
        Assert.Equal("Unwatched", fields.GetProperty("Filter").GetString());
        Assert.Equal(17, fields.EnumerateObject().Count());
        Assert.Equal("Card", fields.GetProperty("WatchStyle").GetString());
        Assert.True(fields.GetProperty("ShowUnairedNextUp").GetBoolean());
    }

    [Theory]
    [InlineData("""{"settings":{"version":4,"features":{"debrid_settings":{"key":"private"}}}}""")]
    [InlineData("""{"settings":{"version":1,"preferences":{"UnknownOnly":true}}}""")]
    [InlineData("""{"settings":{"version":1,"preferences":{"RotationSeconds":-1}}}""")]
    [InlineData("""{"settings":{"version":1,"preferences":{"Sort":"unexpected"}}}""")]
    [InlineData("""{"settings":{"version":1,"preferences":{"PreferredAudioLanguage":"en,fr"}}}""")]
    [InlineData("""{"settings":{"version":1,"preferences":{"PreferredSubtitleLanguage":"default"}}}""")]
    [InlineData("""{"settings":{"version":1,"preferences":{"RotateFeatured":false,"RotateFeatured":true}}}""")]
    [InlineData("""{"settings":null}""")]
    public async Task MalformedOrUnrecognizedSettingsAreNeverReplaced(string payload)
    {
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply(payload);
        var error = await Assert.ThrowsAsync<AccountException>(() => profile.ReadSettingsAsync(1, default));
        Assert.DoesNotContain("private", error.ToString());
        Assert.DoesNotContain(handler.Calls, call => call.Method == "PUT");
    }

    [Fact]
    public async Task AConcurrentEditToAnUnknownFieldPreventsReplacingTheDocument()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        handler.Reply(WinUISettings);
        handler.Reply(Profiles);
        var basis = await profile.ReadSettingsAsync(1, default);
        handler.Reply(Profiles);
        handler.Reply(WinUISettings.Replace("future", "another-device"));
        await Assert.ThrowsAsync<AccountException>(() => profile.PushSettingsAsync(1, basis, new(new(), []), default));
        Assert.DoesNotContain(handler.Calls, call => call.Method == "PUT");
    }

    [Fact]
    public async Task SettingsRejectAChangedSlotBeforeReadingOrWriting()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        await Assert.ThrowsAsync<AccountException>(() => profile.ReadSettingsAsync(2, default));
        handler.Reply(WinUISettings);
        handler.Reply(Profiles.Replace("profile-1", "another-id"));
        await Assert.ThrowsAsync<AccountException>(() => profile.ReadSettingsAsync(1, default));
        (_, profile) = await OpenFirstProfileAsync();
        handler.Reply(WinUISettings);
        handler.Reply(Profiles);
        var basis = await profile.ReadSettingsAsync(1, default);
        handler.Reply(Profiles.Replace("\"pin_enabled\":false", "\"pin_enabled\":true"));
        await Assert.ThrowsAsync<AccountException>(() => profile.PushSettingsAsync(1, basis, new(new(), []), default));
        Assert.DoesNotContain(handler.Calls, call => call.Method == "PUT");
    }
}
