using System.Text;
using Nuvio.Application.Migration;
using Nuvio.Application.Settings;
using Nuvio.Domain.Migration;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Migration;
using Nuvio.Infrastructure.Settings;
using Nuvio.Windows.Accounts;
using Nuvio.Windows.Migration;

namespace Nuvio.Tests.Migration;

public sealed class PreferenceMigrationTests : IDisposable
{
    private const string Watching = "nuvio_continue_watching_preferences.properties";
    private const string Theme = "nuvio_theme_settings.properties";
    private const string Search = "nuvio_search_history.properties";
    private const string Player = "nuvio_player_settings.properties";
    private const string Key = "continue_watching_preferences_3";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-guest-preferences-");
    private readonly MigrationWorkspace files = new(DpapiProtector.Protect, DpapiProtector.Unprotect, WindowsCopyGuard.VerifyInput);
    private readonly KotlinDataProtection protection = new();
    private ProfileMigration Tool => new(files, new KotlinProfileCodec(protection));
    private string Source => root.CreateSubdirectory("source").FullName;
    private string Work => Path.Combine(root.FullName, "work");
    private string Guest => Path.Combine(Work, "profile");
    private string Output => Path.Combine(root.FullName, "output");

    private async Task<ProfileSettingsService> ImportAsync()
    {
        await Tool.ImportAsync(Source, 3, Work);
        var service = new ProfileSettingsService(new JsonProfileSettingsStore(Guest));
        await service.LoadAsync();
        return service;
    }

    private async Task VerifyReturnAsync(ProfileSettings value)
    {
        var returned = Path.Combine(root.FullName, "returned");
        await Tool.ImportAsync(Output, 3, returned);
        Assert.Equal(value, (await files.ReadGuestAsync(returned, 3, default)).Settings);
        var rollback = Path.Combine(root.FullName, "original");
        await Tool.RollbackAsync(Work, rollback);
        foreach (var path in Directory.GetFiles(Source))
            Assert.Equal(await File.ReadAllBytesAsync(path),
                await File.ReadAllBytesAsync(Path.Combine(rollback, Path.GetFileName(path))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WatchingPreferencesRoundTripWithoutReinterpretingDismissals(bool encrypted)
    {
        const string payload = """
            {"version":8,"style":"Poster","sort_mode":"STREAMING_STYLE","click_action":"DETAILS_FOR_UPCOMING","isVisible":false,"upNextFromFurthestEpisode":false,"show_unaired_next_up":false,"use_episode_thumbnails_in_cw":false,"dismissedNextUpKeys":["series|3|5","series","series"],"future":{"flag":true}}
            """;
        const string prefix = @"enc\:dpapi\:v1\:";
        var value = encrypted ? prefix + Convert.ToBase64String(protection.Protect(Encoding.UTF8.GetBytes(payload))) : payload;
        const string previous = "continue_watching_preferences_1={\"opaque\":\"other-slot\"}\r\n" +
            "continue_watching_preferences_3={\"style\":\"Card\"}\r\n";
        var input = previous + "continue_watching_preferences_\\u0033=" + value;
        await File.WriteAllTextAsync(Path.Combine(Source, Watching), input);
        var settings = await ImportAsync();
        Assert.Equal(new ProfileSettings(ShowContinueWatching: false, WatchStyle: ContinueWatchingStyle.Poster,
            WatchOrder: ContinueWatchingOrder.Streaming, WatchAction: ContinueWatchingAction.DetailsForUpcoming,
            PreferFurthestEpisode: false, ShowUnairedNextUp: false, UseEpisodeThumbnails: false), settings.Current);
        Assert.DoesNotContain("series", await File.ReadAllTextAsync(Path.Combine(Guest, "settings.json")));
        var requested = new ProfileSettings(WatchStyle: ContinueWatchingStyle.Wide, WatchOrder: ContinueWatchingOrder.SplitUpcoming,
            WatchAction: ContinueWatchingAction.Details);
        await settings.SaveAsync(requested);
        await Tool.ExportAsync(Work, Output);
        var file = await File.ReadAllTextAsync(Path.Combine(Output, Watching));
        Assert.StartsWith(previous + Key + "=", file);
        var result = file[(previous.Length + Key.Length + 1)..];
        if (encrypted)
        {
            Assert.StartsWith(prefix, result);
            Assert.DoesNotContain("series", result);
            result = Encoding.UTF8.GetString(protection.Unprotect(Convert.FromBase64String(result[prefix.Length..].Replace(@"\=", "="))));
        }
        else result = result.Replace(@"\:", ":");
        Assert.Contains("\"version\":8", result);
        Assert.Contains("\"sort_mode\":\"SPLIT_UPCOMING\"", result);
        Assert.Contains("\"click_action\":\"DETAILS\"", result);
        Assert.Contains("\"style\":\"Wide\"", result);
        Assert.Contains("\"dismissedNextUpKeys\":[\"series|3|5\",\"series\",\"series\"]", result);
        Assert.Contains("\"future\":{\"flag\":true}", result);
        await VerifyReturnAsync(requested);
    }

    [Fact]
    public async Task NewWatchingFlagsUseKotlinDefaultsAndWriteOnlyChangedKeys()
    {
        await File.WriteAllTextAsync(Path.Combine(Source, Watching), Key + "={}");
        var service = await ImportAsync();
        Assert.False(service.Current.BlurNextUp);
        Assert.True(service.Current.ShowPremieres);
        Assert.True(service.Current.ResumePromptOnLaunch);
        var changed = service.Current with { BlurNextUp = true, ResumePromptOnLaunch = false };
        await service.SaveAsync(changed);
        await Tool.ExportAsync(Work, Output);
        var returned = await File.ReadAllTextAsync(Path.Combine(Output, Watching));
        Assert.Equal(Key + "={\"blur_continue_watching_next_up\":true,\"showResumePromptOnLaunch\":false}",
            returned.Replace(@"\:", ":"));
        await VerifyReturnAsync(changed);
    }

    [Theory]
    [InlineData("show_premieres_in_cw", "false")]
    [InlineData("blur_continue_watching_next_up", "true")]
    [InlineData("showResumePromptOnLaunch", "false")]
    public async Task AProtectedCopyCanContainJustOneWatchingFlag(string key, string value)
    {
        var data = protection.Protect(Encoding.UTF8.GetBytes($"{{\"{key}\":{value}}}"));
        await File.WriteAllTextAsync(Path.Combine(Source, Watching), Key + @"=enc\:dpapi\:v1\:" + Convert.ToBase64String(data));
        var service = await ImportAsync();
        Assert.Equal(new ProfileSettings(BlurNextUp: key == "blur_continue_watching_next_up",
            ShowPremieres: key != "show_premieres_in_cw", ResumePromptOnLaunch: key != "showResumePromptOnLaunch"),
            service.Current);
        await service.SaveAsync(new());
        await Tool.ExportAsync(Work, Output);
        Assert.StartsWith(Key + @"=enc\:dpapi\:v1\:", await File.ReadAllTextAsync(Path.Combine(Output, Watching)));
        await VerifyReturnAsync(new());
    }

    [Fact]
    public async Task EditingOneFieldPreservesUnknownTokensWithoutAddingMissingFields()
    {
        const string input = Key + "={\"style\":\"TABLE\",\"sort_mode\":\"FUTURE\",\"click_action\":\"CUSTOM\"}";
        await File.WriteAllTextAsync(Path.Combine(Source, Watching), input);
        var settings = await ImportAsync();
        Assert.Equal(new(), settings.Current);
        var unchanged = Path.Combine(root.FullName, "unchanged");
        await Tool.ExportAsync(Work, unchanged);
        Assert.Equal(input, await File.ReadAllTextAsync(Path.Combine(unchanged, Watching)));
        await settings.SaveAsync(settings.Current with { ShowContinueWatching = false });
        await Tool.ExportAsync(Work, Output);
        var returned = await File.ReadAllTextAsync(Path.Combine(Output, Watching));
        Assert.Equal(input[..^1] + ",\"isVisible\":false}", returned.Replace(@"\:", ":"));
    }

    [Theory]
    [InlineData("""{"isVisible":"false"}""")]
    [InlineData("""{"use_episode_thumbnails_in_cw":null}""")]
    [InlineData("""{"show_premieres_in_cw":"true"}""")]
    [InlineData("""{"blur_continue_watching_next_up":0}""")]
    [InlineData("""{"showResumePromptOnLaunch":null}""")]
    [InlineData("""{"style":"Card","style":"Wide"}""")]
    [InlineData("""{"click_action":5}""")]
    public async Task InvalidWatchingValuesCannotProduceAGuest(string value)
    {
        await File.WriteAllTextAsync(Path.Combine(Source, Watching), Key + "=" + value);
        await Assert.ThrowsAsync<MigrationException>(() => Tool.ImportAsync(Source, 3, Work));
        Assert.False(Directory.Exists(Work));
    }

    [Fact]
    public async Task AWorkspaceWithQueuedNextUpChangesCannotBeOpenedAsAGuest()
    {
        await File.WriteAllTextAsync(Path.Combine(Source, Watching), Key + "={}");
        await ImportAsync();
        await new JsonProfileSettingsStore(Guest).WriteAsync(new ProfileSettingsState(new())
        {
            NextUp = new NextUpVisibility([], [new NextUpKey("series", 1, 3)])
        }, default);
        await Assert.ThrowsAsync<MigrationException>(() => Tool.InspectWorkspaceAsync(Work));
    }

    [Fact]
    public async Task OnlySelectedChoicesMoveIntoTheGuestWhileHistoryAndPrivateFieldsStayOpaque()
    {
        const string appearance = """
            selected_theme_1=GOLD
            selected_theme_3=WHITE
            selected_theme_3=ARCTIC_BLUE
            amoled_enabled_3=true
            custom_theme_colors_3={"opaque":"legacy-only"}
            """;
        const string search = """
            recent_searches_enabled_3=true
            search_history_3=["legacy-only query"]
            """;
        const string player = """
            preferred_audio_language_3=pt-br
            preferred_subtitle_language_3=zh-tw
            preferred_audio_language_4=en
            introdb_api_key_3=enc\:dpapi\:v1\:legacy-only
            other_set_3=["legacy-only","a","b"]
            """;
        await File.WriteAllTextAsync(Path.Combine(Source, Theme), appearance);
        await File.WriteAllTextAsync(Path.Combine(Source, Search), search);
        await File.WriteAllTextAsync(Path.Combine(Source, Player), player);
        var service = await ImportAsync();
        Assert.Equal(new ProfileSettings(ColorTheme: ProfileTheme.ArcticBlue, Amoled: true, RecentSearchesEnabled: true,
            PreferredAudioLanguage: "pt-BR", PreferredSubtitleLanguage: "zh-TW"), service.Current);
        Assert.Empty(service.RecentSearches);
        foreach (var path in Directory.EnumerateFiles(Guest))
            Assert.DoesNotContain("legacy-only", await File.ReadAllTextAsync(path));

        await service.RecordSearchAsync("guest-only query", true);
        var changed = new ProfileSettings(ColorTheme: ProfileTheme.RoseGold, PreferredAudioLanguage: "zh-CN",
            PreferredSubtitleLanguage: "es-419");
        await service.SaveAsync(changed);
        await Tool.ExportAsync(Work, Output);
        Assert.Equal(appearance.Replace("ARCTIC_BLUE", "ROSE_GOLD").Replace("true", "false"),
            await File.ReadAllTextAsync(Path.Combine(Output, Theme)));
        Assert.Equal(search.Replace("true", "false"), await File.ReadAllTextAsync(Path.Combine(Output, Search)));
        Assert.Equal(player.Replace("pt-br", "zh-cn").Replace("zh-tw", "es-419"),
            await File.ReadAllTextAsync(Path.Combine(Output, Player)));
        await VerifyReturnAsync(changed);
    }

    [Theory]
    [InlineData("TopBar", DesktopNavigationLayout.TopBar, DesktopNavigationLayout.Sidebar)]
    [InlineData("sIdEbAr", DesktopNavigationLayout.Sidebar, DesktopNavigationLayout.TopBar)]
    public async Task NavigationRoundTripsOnlyTheSelectedSlot(string source, DesktopNavigationLayout expected,
        DesktopNavigationLayout replacement)
    {
        const string other = "desktop_navigation_layout_2=Sidebar\n";
        const string key = "desktop_navigation_layout_3=";
        await File.WriteAllTextAsync(Path.Combine(Source, Theme), other + key + source);
        var settings = await ImportAsync();
        Assert.Equal(expected, settings.Current.DesktopNavigation);
        var draft = settings.Current with { DesktopNavigation = replacement };
        await settings.SaveAsync(draft);
        await Tool.ExportAsync(Work, Output);
        Assert.Equal(other + key + replacement, await File.ReadAllTextAsync(Path.Combine(Output, Theme)));
        await VerifyReturnAsync(draft);
    }

    [Fact]
    public async Task ClearingFallbackRemovesEveryDefinitionOnlyForTheSelectedSlot()
    {
        const string other = "# untouched\r\nsecondary_preferred_audio_language_4=tr\r\n";
        const string preferences = "secondary_preferred_audio_language_3=fr\r\n" + other +
            "secondary_preferred_audio_language_\\u0033 : pt-\\\r\n  br\r\n" +
            "secondary_preferred_subtitle_language_3=zh_TW\r\n";
        await File.WriteAllTextAsync(Path.Combine(Source, Player), preferences);
        var service = await ImportAsync();
        Assert.Equal(new ProfileSettings(SecondaryAudioLanguage: "pt-BR", SecondarySubtitleLanguage: "zh-TW"), service.Current);
        var edited = new ProfileSettings(SecondarySubtitleLanguage: "es-419");
        await service.SaveAsync(edited);
        await Tool.ExportAsync(Work, Output);
        Assert.Equal(other + "secondary_preferred_subtitle_language_3=es-419\r\n",
            await File.ReadAllTextAsync(Path.Combine(Output, Player)));
        await VerifyReturnAsync(edited);
    }

    [Fact]
    public async Task ResettingTheLastSlotKeyRetainsAReimportableDefault()
    {
        await File.WriteAllTextAsync(Path.Combine(Source, Player), "secondary_preferred_audio_language_3=tr");
        var service = await ImportAsync();
        Assert.Equal("tr", service.Current.SecondaryAudioLanguage);
        await service.SaveAsync(new());
        await Tool.ExportAsync(Work, Output);
        Assert.Equal("preferred_audio_language_3=device\n", await File.ReadAllTextAsync(Path.Combine(Output, Player)));
        await VerifyReturnAsync(new());
    }

    [Fact]
    public async Task ClearingTheOnlySecondaryLanguageLeavesNoHiddenSelection()
    {
        await File.WriteAllTextAsync(Path.Combine(Source, Player),
            "preferred_audio_language_3=device\nsecondary_preferred_subtitle_language_3=ja");
        var service = await ImportAsync();
        Assert.Equal("ja", service.Current.SecondarySubtitleLanguage);
        await service.SaveAsync(new());
        await Tool.ExportAsync(Work, Output);
        Assert.Equal("preferred_audio_language_3=device\n", await File.ReadAllTextAsync(Path.Combine(Output, Player)));
        await VerifyReturnAsync(new());
    }

    [Fact]
    public async Task TrackPoliciesReturnThroughSlotKeysWithoutOverwritingOtherProfiles()
    {
        const string other = "subtitle_use_forced_subtitles_4=false\n";
        await File.WriteAllTextAsync(Path.Combine(Source, Player), other +
            "preferred_audio_language_3=original\npreferred_subtitle_language_3=forced\nsubtitle_use_forced_subtitles_3=false");
        var service = await ImportAsync();
        Assert.Equal(new ProfileSettings(PreferredAudioLanguage: "original", PreferredSubtitleLanguage: "forced",
            UseForcedSubtitles: false), service.Current);
        var edited = new ProfileSettings(SecondaryAudioLanguage: "original", SecondarySubtitleLanguage: "forced");
        await service.SaveAsync(edited);
        await Tool.ExportAsync(Work, Output);
        var properties = await File.ReadAllTextAsync(Path.Combine(Output, Player));
        Assert.StartsWith(other, properties);
        Assert.Contains("subtitle_use_forced_subtitles_3=true", properties);
        await VerifyReturnAsync(edited);
    }

    [Fact]
    public async Task UnknownThemesAndUnsupportedTrackPoliciesSurviveUnrelatedEdits()
    {
        const string appearance = "selected_theme_3=CUSTOM\namoled_enabled_3=false";
        const string player = "preferred_audio_language_3=future\npreferred_subtitle_language_3=future\n" +
            "secondary_preferred_audio_language_3=future\nsecondary_preferred_subtitle_language_3=future";
        await File.WriteAllTextAsync(Path.Combine(Source, Theme), appearance);
        await File.WriteAllTextAsync(Path.Combine(Source, Player), player);
        var service = await ImportAsync();
        Assert.Equal(new(), service.Current);
        await service.SaveAsync(service.Current with { Amoled = true });
        await Tool.ExportAsync(Work, Output);
        Assert.Equal(appearance.Replace("false", "true"), await File.ReadAllTextAsync(Path.Combine(Output, Theme)));
        Assert.Equal(player, await File.ReadAllTextAsync(Path.Combine(Output, Player)));
    }

    [Fact]
    public async Task GuestChangesCreateOnlyTheMissingSlotKeysThatWereEdited()
    {
        await File.WriteAllTextAsync(Path.Combine(Source, Theme), "selected_theme_3=OCEAN");
        var settings = await ImportAsync();
        var changed = settings.Current with
        {
            WatchOrder = ContinueWatchingOrder.Streaming, ShowContinueWatching = false,
            RecentSearchesEnabled = true, PreferredAudioLanguage = "default"
        };
        await settings.SaveAsync(changed);
        await settings.RecordSearchAsync("guest-only", true);
        await Tool.ExportAsync(Work, Output);
        Assert.Equal("preferred_audio_language_3=default\n", await File.ReadAllTextAsync(Path.Combine(Output, Player)));
        Assert.Equal("recent_searches_enabled_3=true\n", await File.ReadAllTextAsync(Path.Combine(Output, Search)));
        Assert.Equal(Key + "={\"isVisible\":false,\"sort_mode\":\"STREAMING_STYLE\"}\n",
            (await File.ReadAllTextAsync(Path.Combine(Output, Watching))).Replace(@"\:", ":"));
        await VerifyReturnAsync(changed);
    }

    [Theory]
    [InlineData(Theme, "selected_theme_2=CRIMSON")]
    [InlineData(Player, "introdb_api_key_3=legacy-only")]
    [InlineData(Search, "search_history_3=[\"legacy-only query\"]")]
    [InlineData(Search, "recent_searches_enabled_3=not-bool")]
    [InlineData(Theme, "amoled_enabled_3=enc\\:dpapi\\:v1\\:legacy-only")]
    public async Task PrivateOrMalformedValuesDoNotBecomeAProfile(string name, string value)
    {
        await File.WriteAllTextAsync(Path.Combine(Source, name), value);
        var error = await Assert.ThrowsAsync<MigrationException>(() => Tool.ImportAsync(Source, 3, Work));
        Assert.DoesNotContain("legacy-only", error.ToString());
        Assert.False(Directory.Exists(Work));
    }

    public void Dispose() => root.Delete(recursive: true);
}
