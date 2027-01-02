using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Settings;

namespace Nuvio.Tests.Settings;

public sealed class InterfacePresetTests
{
    [Fact]
    public void BuiltInsPreservePersonalChoicesAndProduceValidDrafts()
    {
        var original = new ProfileSettings(PreferredAudioLanguage: "tr", RecentSearchesEnabled: true)
        {
            Home = new() { Rows = "unwatched,-recent", Navigation = "Discover,Home,Library,Calendar" },
            Player = new() { BackSeconds = 5, ForwardSeconds = 30, NextEpisode = NextEpisodeMode.Countdown }
        };
        var styles = Enum.GetValues<InterfaceStyle>().Select(style => InterfacePreset.Apply(style, original)).ToList();
        Assert.Equal(6, styles.Distinct().Count());
        Assert.All(styles, draft =>
        {
            Assert.True(draft.IsValid());
            Assert.Equal(original.Home.Rows, draft.Home.Rows);
            Assert.Equal(original.Home.Navigation, draft.Home.Navigation);
            Assert.Equal(original.PreferredAudioLanguage, draft.PreferredAudioLanguage);
            Assert.True(draft.RecentSearchesEnabled);
            Assert.Equal(NextEpisodeMode.Countdown, draft.Player.NextEpisode);
            Assert.Equal(5, draft.Player.BackSeconds);
            Assert.Equal(30, draft.Player.ForwardSeconds);
        });
    }

    [Fact]
    public void NameReplacementAndDeletionAreCaseInsensitiveAndDoNotMutateEarlierDrafts()
    {
        var first = InterfacePreset.Capture("  Cinema room ", new());
        var original = new PresetBook().Save(first);
        var second = original.Save(first with { Name = "cinema room", Theme = ProfileTheme.RoseGold });
        Assert.Equal("Cinema room", Assert.Single(original.Items).Name);
        Assert.Equal(ProfileTheme.RoseGold, Assert.Single(second.Items).Theme);
        Assert.Empty(second.Remove("CINEMA ROOM").Items);
        Assert.Throws<ArgumentException>(() => original.Save(first with { Name = " " }));
        var full = new PresetBook();
        for (var i = 0; i < PresetBook.Capacity; i++) full = full.Save(first with { Name = i.ToString() });
        Assert.Throws<ArgumentException>(() => full.Save(first));
        Assert.True(full.Save(first with { Name = "0" }).IsValid());
    }

    [Fact]
    public async Task CustomizationsRoundTripThroughLocalAndPortableStorageWithoutLocalNavigationHistory()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "export.json");
            var service = new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName));
            var custom = new ProfileSettings
            {
                Appearance = new() { Accent = AccentSource.Custom, CustomAccent = 0x1040A3, DynamicAccent = false,
                    Scale = 125, BaseColor = 0x020202, SurfaceColor = 0x111018, BorderColor = 0x667788,
                    Corners = CornerStyle.Pill, Background = BackgroundStyle.Mica, PlayerOpacity = 68 },
                Library = new(PosterStyle.Square, 224, PosterHover.Lift, PosterProgress.Circle),
                Home = new() { BannerHeight = 32, Rows = "unwatched,-saved", StartupPage = StartupPage.LastTab },
                Player = new() { BackSeconds = 5, ForwardSeconds = 40 }
            };
            var preset = InterfacePreset.Capture("Weekend", custom);
            custom = custom with { Presets = new PresetBook().Save(preset) };
            await service.SaveAsync(custom);
            await service.SetLastTabAsync("Library");
            await service.ExportAsync(path, custom);
            var restored = new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName));
            await restored.LoadAsync();
            Assert.Equal("Library", restored.LastTab);
            Assert.Equal(custom, restored.Current);
            var shared = await restored.PreviewImportAsync(path, new());
            Assert.Equal(custom, shared);
            Assert.DoesNotContain("\"LastTab\":", await File.ReadAllTextAsync(path));
            var privateDraft = new ProfileSettings(RecentSearchesEnabled: true, PreferredSubtitleLanguage: "fr");
            var applied = Assert.Single(shared.Presets.Items).Apply(privateDraft);
            Assert.True(applied.RecentSearchesEnabled);
            Assert.Equal("fr", applied.PreferredSubtitleLanguage);
            Assert.Equal(custom.Appearance, applied.Appearance);
            Assert.Equal(PreferenceFields.None, new ProfileSettingsState(custom).Edit(custom, shared, true).Pending);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void EditingOneGroupPreservesConcurrentEditsToOtherGroups()
    {
        var initial = new ProfileSettings();
        var local = initial with { Appearance = new() { Background = BackgroundStyle.Acrylic } };
        var remote = initial with { Home = new() { BannerHeight = 0 }, Player = new() { ForwardSeconds = 20 } };
        var saved = new ProfileSettingsState(initial).Edit(initial, local, true);
        Assert.Equal(PreferenceFields.Appearance, saved.Pending);
        Assert.Equal(remote with { Appearance = local.Appearance }, saved.Merge(remote));
        Assert.False((initial with { Appearance = new() { Scale = 0 } }).IsValid());
        Assert.False((initial with { Appearance = new() { BorderColor = 0x1000000 } }).IsValid());
        Assert.False((initial with { Appearance = new() { PlayerOpacity = 101 } }).IsValid());
    }
}
