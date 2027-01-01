using System.Net;
using System.Text;
using System.Text.Json.Nodes;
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

    private void ConfirmSettingsPut()
    {
        handler.Reply("", HttpStatusCode.NoContent);
        handler.BeforeResponse = call =>
        {
            if (call.Method != "PUT") return;
            handler.BeforeResponse = null;
            handler.Reply(call.Body!);
        };
    }

    private void QueueSettingsWrite(string basis)
    {
        handler.Reply(basis);
        handler.Reply(Profiles);
        handler.Reply(Profiles);
        handler.Reply(basis);
    }

    private sealed class DelayedReadback : HttpContent
    {
        private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<string> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Started => started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        public void Complete(string payload) => reply.SetResult(payload);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            started.SetResult();
            var value = await reply.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await stream.WriteAsync(Encoding.UTF8.GetBytes(value));
        }
    }

    [Fact]
    public async Task NativeSettingsPreserveRemoteKeysWithoutSendingLocalExtensionData()
    {
        const string remote = """
            {"settings":{"version":1,"preferences":{"StartFullscreen":true,"FutureChoice":"future",
              "Ambient":{"Home":false,"FutureGlow":true}},"later":{"flag":true}}}
            """;
        var (_, profile) = await OpenFirstProfileAsync();
        var root = Directory.CreateTempSubdirectory("nuvio-native-settings-");
        try
        {
            var local = Path.Combine(root.FullName, "settings.json");
            await File.WriteAllTextAsync(local, """
                {"Version":1,"Settings":{"RotationSeconds":20,"ProviderToken":"local-secret",
                 "ColorTheme":"Jade","Amoled":true,"RecentSearchesEnabled":true,
                 "Ambient":{"Intensity":63,"PrivateKey":"local-draft"},
                 "PreferredAudioLanguage":"es-419","PreferredSubtitleLanguage":"tr"},
                 "Private":"local-private","LocalSearches":["local-query"]}
                """);
            var settings = new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName), profile, 1);
            QueueSettingsWrite(remote);
            ConfirmSettingsPut();
            Assert.True(await settings.SyncAsync());
            Assert.True(settings.Current.StartFullscreen);
            Assert.Equal(20, settings.Current.RotationSeconds);
            Assert.Equal("local-query", Assert.Single(settings.RecentSearches));
            Assert.False(settings.HasPendingChanges);

            var calls = handler.Calls.Where(c => c.Address.Contains("/settings/")).ToArray();
            Assert.Equal(["GET", "GET", "PUT", "GET"], calls.Select(call => call.Method));
            Assert.All(calls, call =>
            {
                Assert.Equal(Server + "/v1/sync/profiles/1/settings/winui", call.Address);
                Assert.Equal("Bearer access", call.Auth);
            });
            var sent = calls[^2].Data.GetProperty("settings");
            Assert.Equal(1, sent.GetProperty("version").GetInt32());
            Assert.True(sent.GetProperty("later").GetProperty("flag").GetBoolean());
            var fields = sent.GetProperty("preferences");
            var ambient = fields.GetProperty("Ambient");
            Assert.Equal(63, ambient.GetProperty("Intensity").GetInt32());
            Assert.False(ambient.GetProperty("Home").GetBoolean());
            Assert.True(ambient.GetProperty("FutureGlow").GetBoolean());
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
            var saved = await File.ReadAllTextAsync(local);
            Assert.DoesNotContain("FutureChoice", saved);
            Assert.DoesNotContain("FutureGlow", saved);
            Assert.Contains("local-draft", saved);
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
        ConfirmSettingsPut();
        await profile.PushSettingsAsync(1, basis, new(new(Filter: LibraryFilter.Unwatched), [new("show", 1, 3)]), default);
        var keys = handler.Calls[^2].Data.GetProperty("settings").GetProperty("hiddenNextUp");
        Assert.Equal("show", Assert.Single(keys.EnumerateArray()).GetProperty("ContentId").GetString());
        var fields = handler.Calls[^2].Data.GetProperty("settings").GetProperty("preferences");
        Assert.Equal("Unwatched", fields.GetProperty("Filter").GetString());
        Assert.Equal(27, fields.EnumerateObject().Count());
        Assert.Equal(74, fields.GetProperty("Ambient").GetProperty("Intensity").GetInt32());
        Assert.Equal("TopBar", fields.GetProperty("DesktopNavigation").GetString());
        Assert.Equal("Balanced", fields.GetProperty("HomeLayout").GetString());
        Assert.Equal("Compact", fields.GetProperty("DetailsLayout").GetString());
        Assert.True(fields.GetProperty("UseForcedSubtitles").GetBoolean());
        Assert.Equal("none", fields.GetProperty("SecondaryAudioLanguage").GetString());
        Assert.Equal("none", fields.GetProperty("SecondarySubtitleLanguage").GetString());
        Assert.Equal("Card", fields.GetProperty("WatchStyle").GetString());
        Assert.True(fields.GetProperty("ShowUnairedNextUp").GetBoolean());
    }

    [Theory]
    [InlineData("""{"settings":{"version":4,"features":{"debrid_settings":{"key":"private"}}}}""")]
    [InlineData("""{"settings":{"version":1,"preferences":{"UnknownOnly":true}}}""")]
    [InlineData("""{"settings":{"version":1,"preferences":{"RotationSeconds":-1}}}""")]
    [InlineData("""{"settings":{"version":1,"preferences":{"Ambient":{"Intensity":101}}}}""")]
    [InlineData("""{"settings":{"version":1,"preferences":{"Ambient":{"Motion":"yes"}}}}""")]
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
        await Assert.ThrowsAsync<SettingsChangedBeforeWriteException>(() =>
            profile.PushSettingsAsync(1, basis, new(new(), []), default));
        Assert.DoesNotContain(handler.Calls, call => call.Method == "PUT");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompetingDocumentBeforePutRetriesOnlyOnceWithTheLatestUnknownFields(bool changesAgain)
    {
        var (_, profile) = await OpenFirstProfileAsync();
        var root = Directory.CreateTempSubdirectory("nuvio-sync-preflight-");
        try
        {
            var service = new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName), profile, 1);
            await service.SaveAsync(new(RotationSeconds: 20));
            var competitor = WinUISettings.Replace("future", "new-choice");
            handler.Reply(WinUISettings);
            handler.Reply(Profiles);
            handler.Reply(Profiles);
            handler.Reply(competitor);
            handler.Reply(competitor);
            handler.Reply(Profiles);
            handler.Reply(Profiles);
            handler.Reply(changesAgain ? WinUISettings : competitor);
            if (changesAgain)
            {
                await Assert.ThrowsAsync<SettingsChangedBeforeWriteException>(() => service.SyncAsync());
                Assert.True(service.HasPendingChanges);
                Assert.DoesNotContain(handler.Calls, c => c.Method == "PUT");
            }
            else
            {
                ConfirmSettingsPut();
                Assert.True(await service.SyncAsync());
                Assert.False(service.HasPendingChanges);
                var put = Assert.Single(handler.Calls, c => c.Method == "PUT");
                var fields = put.Data.GetProperty("settings").GetProperty("preferences");
                Assert.Equal("new-choice", fields.GetProperty("FutureChoice").GetString());
                Assert.True(fields.GetProperty("StartFullscreen").GetBoolean());
                Assert.Equal(20, fields.GetProperty("RotationSeconds").GetInt32());
            }
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ReassignedProfileStopsASettingsRetryBeforeAnyPut()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        var root = Directory.CreateTempSubdirectory("nuvio-sync-owner-");
        try
        {
            var service = new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName), profile, 1);
            await service.SaveAsync(new(RotationSeconds: 20));
            handler.Reply(WinUISettings);
            handler.Reply(Profiles);
            handler.Reply(Profiles);
            handler.Reply("""{"settings":{}}""");
            handler.Reply("""{"settings":{}}""");
            handler.Reply(Profiles.Replace("profile-1", "replacement"));
            var error = await Assert.ThrowsAsync<AccountException>(() => service.SyncAsync());
            Assert.True(error.ProfileRetired);
            Assert.True(service.HasPendingChanges);
            Assert.DoesNotContain(handler.Calls, c => c.Method == "PUT");
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task CompetingReplacementAfterPutKeepsNewerLocalEditsForTheNextSync()
    {
        var (_, profile) = await OpenFirstProfileAsync();
        var root = Directory.CreateTempSubdirectory("nuvio-settings-race-");
        try
        {
            var store = new JsonProfileSettingsStore(root.FullName);
            var settings = new ProfileSettingsService(store, profile, 1);
            await settings.SaveAsync(new(RotationSeconds: 20));
            await settings.SetNextUpHiddenAsync(new("restore", 1, 2), true);
            QueueSettingsWrite(WinUISettings);
            handler.Reply("", HttpStatusCode.NoContent);
            var confirmation = new DelayedReadback();
            handler.Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.OK) { Content = confirmation });
            var running = settings.SyncAsync();
            await confirmation.Started;
            await settings.SaveAsync(settings.Current with { RotationSeconds = 8 });
            await settings.SetNextUpHiddenAsync(new("restore", 1, 2), false);
            await settings.SetNextUpHiddenAsync(new("local", 1, 4), true);
            const string competitor = """
                {"settings":{"version":1,"preferences":{"StartFullscreen":true,"RotationSeconds":30,
                 "ColorTheme":"Crimson","FutureChoice":{"revision":2}},"later":{"flag":false},
                 "hiddenNextUp":[{"ContentId":"restore","Season":1,"Number":2},
                                 {"ContentId":"remote","Season":3,"Number":7,"future":{"flag":true}}]}}
                """;
            confirmation.Complete(competitor);
            await Assert.ThrowsAsync<AccountException>(() => running);
            Assert.True(settings.HasPendingChanges);
            Assert.Single(handler.Calls, call => call.Method == "PUT");

            var reopened = new ProfileSettingsService(store, profile, 1);
            await reopened.LoadAsync();
            Assert.True(reopened.HasPendingChanges);
            Assert.Equal(8, reopened.Current.RotationSeconds);
            QueueSettingsWrite(competitor);
            ConfirmSettingsPut();
            Assert.True(await reopened.SyncAsync());
            Assert.False(reopened.HasPendingChanges);
            Assert.True(reopened.Current.StartFullscreen);
            Assert.Equal(ProfileTheme.Crimson, reopened.Current.ColorTheme);
            var writes = handler.Calls.Where(call => call.Method == "PUT").ToArray();
            Assert.Equal(2, writes.Length);
            var blob = writes[1].Data.GetProperty("settings");
            Assert.False(blob.GetProperty("later").GetProperty("flag").GetBoolean());
            var fields = blob.GetProperty("preferences");
            Assert.Equal(8, fields.GetProperty("RotationSeconds").GetInt32());
            Assert.Equal(2, fields.GetProperty("FutureChoice").GetProperty("revision").GetInt32());
            var keys = blob.GetProperty("hiddenNextUp").EnumerateArray()
                .ToDictionary(row => row.GetProperty("ContentId").GetString()!);
            Assert.Equal(2, keys.Count);
            Assert.True(keys.ContainsKey("local"));
            Assert.True(keys["remote"].GetProperty("future").GetProperty("flag").GetBoolean());
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("extension")]
    [InlineData("unavailable")]
    public async Task InterruptedConfirmationCanAcknowledgeAnAppliedWriteWithoutEchoingIt(string interruption)
    {
        var (_, profile) = await OpenFirstProfileAsync();
        var root = Directory.CreateTempSubdirectory("nuvio-settings-confirm-");
        try
        {
            var store = new JsonProfileSettingsStore(root.FullName);
            var settings = new ProfileSettingsService(store, profile, 1);
            await settings.SaveAsync(new(RotationSeconds: 20));
            using var cancel = new CancellationTokenSource();
            QueueSettingsWrite(WinUISettings);
            handler.Reply("", HttpStatusCode.NoContent);
            string? accepted = null;
            handler.BeforeResponse = call =>
            {
                if (call.Method != "PUT") return;
                var response = JsonNode.Parse(call.Body!)!;
                if (interruption == "extension")
                    response["settings"]!["later"]!["flag"] = false;
                accepted = response.ToJsonString();
                handler.Reply(accepted, interruption == "unavailable" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
                handler.BeforeResponse = _ =>
                {
                    handler.BeforeResponse = null;
                    if (interruption == "cancel") cancel.Cancel();
                };
            };
            if (interruption == "cancel")
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => settings.SyncAsync(cancel.Token));
            else
                await Assert.ThrowsAsync<AccountException>(() => settings.SyncAsync());

            Assert.True(settings.HasPendingChanges);
            Assert.NotNull(accepted);
            var restarted = new ProfileSettingsService(store, profile, 1);
            handler.Reply(accepted);
            handler.Reply(Profiles);
            await restarted.SyncAsync();
            Assert.False(restarted.HasPendingChanges);
            Assert.True(restarted.Current.StartFullscreen);
            Assert.Equal(20, restarted.Current.RotationSeconds);
            Assert.Equal(["GET", "GET", "PUT", "GET", "GET"],
                handler.Calls.Where(call => call.Address.Contains("/settings/")).Select(call => call.Method));
        }
        finally { root.Delete(true); }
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
