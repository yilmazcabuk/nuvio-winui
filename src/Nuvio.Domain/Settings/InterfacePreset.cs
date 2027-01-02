namespace Nuvio.Domain.Settings;

public enum InterfaceStyle { Cinema, Minimal, InformationRich, TV, Desktop, OLED }

// Presets never contain another preset book, credentials, searches, or account preferences.
public sealed record InterfacePreset(string Name, ProfileTheme Theme, bool Amoled,
    DesktopNavigationLayout Navigation, HomeLayout Layout, DetailsLayout Details,
    ContinueWatchingStyle WatchStyle, bool RotateFeatured, bool ShowContinueWatching,
    AppearanceCustomization Appearance, HomeCustomization Home, LibraryCustomization Library, PlayerCustomization Player)
{
    public static InterfacePreset Capture(string name, ProfileSettings value) =>
        new(name.Trim(), value.ColorTheme, value.Amoled, value.DesktopNavigation, value.HomeLayout, value.DetailsLayout,
            value.WatchStyle, value.RotateFeatured, value.ShowContinueWatching,
            value.Appearance, value.Home, value.Library, value.Player);

    public bool IsValid() => Name is { Length: > 0 and <= 40 } && Name == Name.Trim() && !Name.Any(char.IsControl) &&
        Enum.IsDefined(Theme) && Enum.IsDefined(Navigation) && Enum.IsDefined(Layout) && Enum.IsDefined(Details) &&
        Enum.IsDefined(WatchStyle) && Appearance?.IsValid() == true && Home?.IsValid() == true &&
        Library?.IsValid() == true && Player?.IsValid() == true;

    public ProfileSettings Apply(ProfileSettings value) => value with
    {
        ColorTheme = Theme, Amoled = Amoled, DesktopNavigation = Navigation, HomeLayout = Layout,
        DetailsLayout = Details, WatchStyle = WatchStyle, RotateFeatured = RotateFeatured,
        ShowContinueWatching = ShowContinueWatching, Appearance = Appearance, Home = Home, Library = Library, Player = Player
    };

    // Built-ins change the look without losing the user's rows, bindings, caption presets or playback behaviour.
    public static ProfileSettings Apply(InterfaceStyle style, ProfileSettings value)
    {
        var home = new HomeCustomization
        {
            Rows = value.Home.Rows, Navigation = value.Home.Navigation, StartupPage = value.Home.StartupPage,
            Shortcuts = value.Home.Shortcuts,
            BannerSource = value.Home.BannerSource, PreviewDelayMs = value.Home.PreviewDelayMs
        };
        var player = value.Player with { Layout = PlayerControlLayout.Floating, TimelineThickness = 4 };
        var normal = value with
        {
            Appearance = new(), ColorTheme = ProfileTheme.White, Amoled = false, DesktopNavigation = DesktopNavigationLayout.TopBar,
            HomeLayout = HomeLayout.Balanced, DetailsLayout = DetailsLayout.Compact, WatchStyle = ContinueWatchingStyle.Card,
            Home = home, Library = new(), Player = player, RotateFeatured = true
        };
        return style switch
        {
            InterfaceStyle.Cinema => normal with
            {
                HomeLayout = HomeLayout.Cinematic, DetailsLayout = DetailsLayout.Cinematic,
                Home = home with { BannerHeight = 75, ShowGenres = false, ShowYear = false, ShowRatings = false },
                Appearance = new() { NavigationOpacity = 40, PlayerOpacity = 48 },
                Player = player with { Layout = PlayerControlLayout.Minimal, TimelineThickness = 2 },
                WatchStyle = ContinueWatchingStyle.Wide
            },
            InterfaceStyle.Minimal => normal with
            {
                HomeLayout = HomeLayout.Compact, RotateFeatured = false,
                Home = home with { UseLogos = false, NavigationStyle = NavigationStyle.Icons, ShowRatings = false,
                    ShowRuntime = false, ShowGenres = false, ShowYear = false, ShowSynopsis = false, Previews = TrailerPreview.Off },
                Library = new() { Style = PosterStyle.Minimal, Hover = PosterHover.None, ShowRatings = false,
                    ShowWatched = false, ShowResolution = false, ShowNewEpisodes = false, Progress = PosterProgress.Hidden },
                Player = player with { Layout = PlayerControlLayout.Minimal },
                Appearance = new() { DynamicAccent = false, Corners = CornerStyle.Slight }
            },
            InterfaceStyle.InformationRich => normal with
            {
                DetailsLayout = DetailsLayout.Cinematic, Home = home with { UseLogos = false },
                Library = new() { ShowShelfBadges = true, ShowResolution = true, ShowWatched = true, ShowRatings = true, ShowNewEpisodes = true },
                Player = player with { Layout = PlayerControlLayout.Unified }
            },
            InterfaceStyle.TV => normal with
            {
                HomeLayout = HomeLayout.Cinematic, WatchStyle = ContinueWatchingStyle.Wide,
                Appearance = new() { Scale = 125 }, Library = new() { PosterWidth = 208, Hover = PosterHover.Highlight },
                Player = player with { TimelineThickness = 8 }, Home = home with { NavigationStyle = NavigationStyle.IconsAndText }
            },
            InterfaceStyle.Desktop => normal with
            {
                DesktopNavigation = DesktopNavigationLayout.Sidebar, HomeLayout = HomeLayout.Compact,
                Library = new() { PosterWidth = 120 }, Home = home with { ExpandSidebar = true },
                Appearance = new() { Corners = CornerStyle.Slight }, WatchStyle = ContinueWatchingStyle.Poster
            },
            InterfaceStyle.OLED => normal with
            {
                Amoled = true, ColorTheme = ProfileTheme.Graphite, RotateFeatured = false,
                Appearance = new() { DynamicAccent = false, SurfaceColor = 0x080808, NavigationOpacity = 100, PlayerOpacity = 96 },
                Home = home with { Previews = TrailerPreview.Off }, Library = new() { Hover = PosterHover.None }
            },
            _ => throw new ArgumentOutOfRangeException(nameof(style))
        };
    }
}

public sealed class PresetBook : IEquatable<PresetBook>
{
    public const int Capacity = 10;
    public IReadOnlyList<InterfacePreset> Items { get; init => field = Array.AsReadOnly(value.ToArray()); } = [];

    public bool IsValid() => Items.Count <= Capacity && Items.All(item => item?.IsValid() == true) &&
        Items.DistinctBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Count() == Items.Count;

    public PresetBook Save(InterfacePreset preset)
    {
        var updated = new PresetBook { Items = [.. Without(preset.Name), preset] };
        if (!updated.IsValid()) throw new ArgumentException("Invalid preset or preset limit reached.", nameof(preset));
        return updated;
    }

    public PresetBook Remove(string name) => new() { Items = Without(name).ToArray() };
    private IEnumerable<InterfacePreset> Without(string name) =>
        Items.Where(item => !item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public bool Equals(PresetBook? other) => other != null && Items.SequenceEqual(other.Items);
    public override bool Equals(object? obj) => obj is PresetBook other && Equals(other);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in Items) hash.Add(item);
        return hash.ToHashCode();
    }
}
