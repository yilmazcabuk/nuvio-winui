using Nuvio.Application.Localization;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Settings;

namespace Nuvio.Tests.Settings;

public sealed class HomeCustomizationTests
{
    private const string Catalog = "catalog-1234567890ABCDEF1234567890ABCDEF";

    [Fact]
    public void AHiddenCatalogueKeepsItsPositionAndNewRowsFollowTheChosenOrder()
    {
        var home = new HomeCustomization { Rows = $"saved,-{Catalog},recent,downloads", BannerSource = Catalog };
        Assert.True(home.IsValid());
        string[] available = ["recent", "saved", "tracked", Catalog, "downloads"];
        Assert.Equal(["saved", "recent", "downloads", "tracked"], home.Arrange(available, key => key));
        Assert.Equal(["saved", Catalog, "recent", "downloads", "tracked"],
            home.Arrange(available, key => key, includeHidden: true));
        Assert.Equal(["saved", "recent"], home.Arrange(new[] { "recent", "saved" }, key => key));
        Assert.True(home.Includes("downloads"));
        Assert.False(home.Includes(Catalog));
    }

    [Theory]
    [InlineData("saved,-saved")]
    [InlineData("saved,,recent")]
    [InlineData("genre-drama")]
    [InlineData("catalog-https://provider.invalid/token")]
    [InlineData("folder-../../private")]
    [InlineData("unknown")]
    public void RejectsMalformedRows(string rows) => Assert.False(new HomeCustomization { Rows = rows }.IsValid());

    [Fact]
    public void NavigationRequiresEveryPrimaryTabExactlyOnce()
    {
        var home = new HomeCustomization { Navigation = "Discover,Downloads,Library,Calendar,Party,Home,Collections" };
        Assert.True(home.IsValid());
        Assert.False((home with { Navigation = "Home,Discover,Party" }).IsValid());
        Assert.False((home with { Navigation = "Library,Discover,Home,Discover" }).IsValid());
        Assert.False((home with { Navigation = "Home,Discover,Library,Browser" }).IsValid());
        Assert.False((home with { StartupPage = (StartupPage)91 }).IsValid());
    }

    [Fact]
    public void ShortcutsAreOptionalAndSwappingOrRemovingKeysMaintainsOneBindingPerCommand()
    {
        var home = new HomeCustomization().AssignShortcut("Home", 'H').AssignShortcut("Library", 'L');
        Assert.True(home.IsValid());
        Assert.Equal("Home=H,Library=L", home.Shortcuts);
        home = home.AssignShortcut("Library", 'H');
        Assert.Equal("Home=L,Library=H", home.Shortcuts);
        home = home.AssignShortcut("Calendar", 'L').AssignShortcut("Library", null);
        Assert.Equal("Calendar=L", home.Shortcuts);
        Assert.True(home.IsValid());
        Assert.False((home with { Shortcuts = "Home=F" }).IsValid());
        Assert.False((home with { Shortcuts = "Unknown=U" }).IsValid());
        Assert.False((home with { Shortcuts = "Home=H,Library=H" }).IsValid());
        Assert.False((home with { Shortcuts = "Home=A,Home=H" }).IsValid());
        Assert.False((home with { Shortcuts = "Home=a" }).IsValid());
    }

    [Fact]
    public void CustomHeightAndPreviewDelayAreBounded()
    {
        var home = new HomeCustomization();
        Assert.True(home.IsValid());
        Assert.True((home with { BannerHeight = 0, Previews = TrailerPreview.Off }).IsValid());
        Assert.True((home with { BannerHeight = 100, PreviewDelayMs = 0, Previews = TrailerPreview.Automatic }).IsValid());
        Assert.False((home with { BannerHeight = 101 }).IsValid());
        Assert.False((home with { PreviewDelayMs = -1 }).IsValid());
        Assert.False((home with { BannerSource = "https://addon.invalid/secret" }).IsValid());
    }

    [Fact]
    public void BannerMetadataHidesEachOptionalFieldWithoutLeavingSeparators()
    {
        var film = new LibraryTitle("film", "movie", "Example")
            { Genres = ["Comedy"], Runtime = "65", ReleaseInfo = "2025", ImdbRating = 8.3f };
        var home = new HomeCustomization { ShowRatings = false, ShowGenres = false, ShowRuntime = false, ShowYear = false };
        FeaturedMetadata Format(HomeCustomization settings) => FeaturedMetadata.From(film, new("en"), options: settings);
        var hidden = Format(home);
        Assert.Empty(hidden.Rating);
        Assert.False(hidden.InlineRating);
        Assert.Equal("Movie", hidden.Summary);
        Assert.Equal("Movie  •  2025", Format(home with { ShowYear = true }).Summary);
        Assert.Equal("Movie  •  1h 5m", Format(home with { ShowRuntime = true }).Summary);
        Assert.Equal("Movie  •  Comedy", Format(home with { ShowGenres = true }).Summary);
        Assert.True(Format(home with { ShowRatings = true }).InlineRating);
    }
}
