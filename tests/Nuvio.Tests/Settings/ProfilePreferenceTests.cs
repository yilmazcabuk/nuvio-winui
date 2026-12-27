using Nuvio.Application.Settings;
using Nuvio.Domain.Membership;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Settings;

namespace Nuvio.Tests.Settings;

public sealed class ProfilePreferenceTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-preferences-");
    private ProfileSettingsService Open(string profile = "guest") =>
        new(new JsonProfileSettingsStore(Path.Combine(root.FullName, profile)));

    [Fact]
    public void DefaultsKeepThePreviewAppearanceWithNoSearchRecording()
    {
        var preferences = new ProfileSettings();
        Assert.Equal(ProfileTheme.White, preferences.ColorTheme);
        Assert.False(preferences.Amoled);
        Assert.False(preferences.RecentSearchesEnabled);
        Assert.Equal([ProfileTheme.White, ProfileTheme.Crimson, ProfileTheme.Ocean, ProfileTheme.Violet,
            ProfileTheme.Emerald, ProfileTheme.Amber, ProfileTheme.Rose], ThemeAccess.Available(_ => false));
        Assert.Equal(ProfileTheme.White, ThemeAccess.Resolve((ProfileTheme)999, _ => true));
    }

    [Theory]
    [InlineData(ProfileTheme.Gold, CosmeticEntitlement.GoldTheme)]
    [InlineData(ProfileTheme.Jade, CosmeticEntitlement.JadeTheme)]
    [InlineData(ProfileTheme.RoseGold, CosmeticEntitlement.RoseGoldTheme)]
    [InlineData(ProfileTheme.ArcticBlue, CosmeticEntitlement.ArcticBlueTheme)]
    [InlineData(ProfileTheme.Graphite, CosmeticEntitlement.GraphiteTheme)]
    public async Task EachRestrictedThemeNeedsItsCurrentGrantEvenAfterImport(ProfileTheme theme, CosmeticEntitlement grant)
    {
        var settings = Open();
        var path = Path.Combine(root.FullName, "theme.json");
        await settings.ExportAsync(path, new(ColorTheme: theme, Amoled: true));
        await settings.SaveAsync(await settings.PreviewImportAsync(path, settings.Current));
        var restored = Open();
        await restored.LoadAsync();
        var requested = restored.Current.ColorTheme;
        Assert.Equal(theme, requested);
        Assert.True(restored.Current.Amoled);
        Assert.Equal(ProfileTheme.White, ThemeAccess.Resolve(requested, other => other != grant));
        Assert.Equal(theme, ThemeAccess.Resolve(requested, other => other == grant));
        Assert.Equal(ProfileTheme.White, ThemeAccess.Resolve(requested, _ => false));
        Assert.Equal(theme, restored.Current.ColorTheme);
    }

    [Fact]
    public async Task SearchesRemainLocalToOneProfileUntilCleared()
    {
        var settings = Open();
        await settings.LoadAsync();
        await settings.RecordSearchAsync("before opt-in", true);
        Assert.Empty(root.GetFileSystemInfos());
        await settings.SaveAsync(new(RecentSearchesEnabled: true));
        await settings.RecordSearchAsync("no results", false);
        await settings.RecordSearchAsync("  film  ", true);
        await settings.RecordSearchAsync("Film", true);
        await settings.RecordSearchAsync("東京", true);
        await settings.RecordSearchAsync("film", true);
        Assert.Equal(["film", "東京", "Film"], settings.RecentSearches);
        var transfer = Path.Combine(root.FullName, "export.json");
        await settings.ExportAsync(transfer, settings.Current);
        var json = await File.ReadAllTextAsync(transfer);
        Assert.DoesNotContain("LocalSearches", json);
        Assert.DoesNotContain("film", json);
        var other = Open("other");
        await other.SaveAsync(await other.PreviewImportAsync(transfer, other.Current));
        Assert.True(other.Current.RecentSearchesEnabled);
        Assert.Empty(other.RecentSearches);

        await settings.SaveAsync(new(RecentSearchesEnabled: false));
        Assert.Empty(settings.RecentSearches);
        await settings.RecordSearchAsync("disabled", true);
        var restarted = Open();
        await restarted.LoadAsync();
        await restarted.SaveAsync(new(RecentSearchesEnabled: true));
        Assert.Equal(["film", "東京", "Film"], restarted.RecentSearches);
        await restarted.ClearSearchesAsync();
        await settings.LoadAsync();
        Assert.Empty(settings.RecentSearches);
    }

    [Fact]
    public void HistoryIsBoundedAfterValidationAndDuplicateRemoval()
    {
        string?[] invalid = [null, "", "   ", "X", "A\nB", new string('q', 129)];
        var history = SearchHistory.Normalize(invalid.Concat(["first", " first "])
            .Concat(Enumerable.Range(1, 20).Select(n => $"search-{n}")));
        Assert.Equal(10, history.Count);
        Assert.Equal("first", history[0]);
        Assert.Equal("search-9", history[^1]);
    }

    public void Dispose() => root.Delete(true);
}
