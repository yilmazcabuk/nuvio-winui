using Nuvio.Domain.Playback;

namespace Nuvio.Domain.Settings;

public enum LibrarySort { Default, AddedDescending, AddedAscending, TitleAscending, TitleDescending }

public enum DesktopNavigationLayout { TopBar, Sidebar }
public enum HomeLayout { Cinematic, Balanced, Compact }
public enum DetailsLayout { Cinematic, Compact }

public enum LibraryFilter { All, Watched, Unwatched }

public enum ContinueWatchingStyle { Card, Wide, Poster }
public enum ContinueWatchingOrder { Default, Streaming, SplitUpcoming }
public enum ContinueWatchingAction { Stream, Details, DetailsForUpcoming }

public static class PlaybackLanguages
{
    // Keep the same language codes and order as the desktop PlaybackLanguage choices.
    internal static IReadOnlyList<string> Tags { get; } = Array.AsReadOnly<string>(
    [
        "af", "sq", "am", "ar", "hy", "az", "eu", "be", "bn", "bs", "bg", "my", "ca", "zh", "zh-CN", "zh-TW",
        "hr", "cs", "da", "nl", "en", "et", "tl", "fi", "fr", "gl", "ka", "de", "el", "gu", "he", "hi",
        "hu", "is", "id", "ga", "it", "ja", "kn", "kk", "km", "ko", "lo", "lv", "lt", "mk", "ms", "ml",
        "mt", "mr", "mn", "ne", "no", "pa", "fa", "pl", "pt", "pt-BR", "ro", "ru", "sr", "si", "sk", "sl",
        "es", "es-419", "sw", "sv", "ta", "te", "th", "tr", "uk", "ur", "uz", "vi", "cy", "zu"
    ]);

    public static IReadOnlyList<string> Audio { get; } = Array.AsReadOnly<string>(["default", "device", "original", .. Tags]);
    public static IReadOnlyList<string> Subtitles { get; } = Array.AsReadOnly<string>(["none", "device", "forced", .. Tags]);
    public static IReadOnlyList<string> SecondaryAudio { get; } = Array.AsReadOnly<string>(["none", "original", .. Tags]);
    public static IReadOnlyList<string> SecondarySubtitles { get; } = Array.AsReadOnly<string>(["none", "forced", .. Tags]);

    public static bool IsAudio(string? value) => value != null && Audio.Contains(value);
    public static bool IsSubtitle(string? value) => value != null && Subtitles.Contains(value);
    public static bool IsSecondaryAudio(string? value) => value != null && SecondaryAudio.Contains(value);
    public static bool IsSecondarySubtitle(string? value) => value != null && SecondarySubtitles.Contains(value);
}

public sealed record AmbientSettings(
    bool Enabled = true,
    int Intensity = 74,
    bool Motion = true,
    bool Player = true,
    bool Home = true,
    bool Details = true,
    bool Streams = true,
    bool Browse = true,
    bool Other = true);

public sealed record ProfileSettings(
    bool RotateFeatured = true,
    int RotationSeconds = 8,
    bool ShowContinueWatching = true,
    bool StartFullscreen = false,
    LibrarySort Sort = LibrarySort.Default,
    LibraryFilter Filter = LibraryFilter.All,
    ProfileTheme ColorTheme = ProfileTheme.White,
    bool Amoled = false,
    bool RecentSearchesEnabled = false,
    string PreferredAudioLanguage = "device",
    string PreferredSubtitleLanguage = "none",
    ContinueWatchingStyle WatchStyle = ContinueWatchingStyle.Card,
    ContinueWatchingOrder WatchOrder = ContinueWatchingOrder.Default,
    ContinueWatchingAction WatchAction = ContinueWatchingAction.Stream,
    bool PreferFurthestEpisode = true,
    bool ShowUnairedNextUp = true,
    bool UseEpisodeThumbnails = true,
    bool BlurNextUp = false,
    bool ShowPremieres = true,
    bool ResumePromptOnLaunch = true,
    string SecondaryAudioLanguage = "none",
    string SecondarySubtitleLanguage = "none",
    bool UseForcedSubtitles = true,
    DesktopNavigationLayout DesktopNavigation = DesktopNavigationLayout.TopBar,
    HomeLayout HomeLayout = HomeLayout.Balanced,
    DetailsLayout DetailsLayout = DetailsLayout.Compact)
{
    public AmbientSettings Ambient { get; init; } = new();

    public static IReadOnlyList<int> RotationIntervals { get; } = Array.AsReadOnly<int>([5, 8, 12, 20, 30]);

    public bool IsValid() =>
        RotationIntervals.Contains(RotationSeconds) && Enum.IsDefined(Sort) && Enum.IsDefined(Filter) &&
        Enum.IsDefined(WatchStyle) && Enum.IsDefined(WatchOrder) && Enum.IsDefined(WatchAction) &&
        Enum.IsDefined(ColorTheme) && Enum.IsDefined(DesktopNavigation) &&
        Enum.IsDefined(HomeLayout) && Enum.IsDefined(DetailsLayout) &&
        Ambient is { Intensity: >= 0 and <= 100 } &&
        PlaybackLanguages.IsAudio(PreferredAudioLanguage) &&
        PlaybackLanguages.IsSubtitle(PreferredSubtitleLanguage) &&
        PlaybackLanguages.IsSecondaryAudio(SecondaryAudioLanguage) &&
        PlaybackLanguages.IsSecondarySubtitle(SecondarySubtitleLanguage);

    public bool CanRotate(bool animationsEnabled) => RotateFeatured && animationsEnabled;

    public TrackLanguages TrackLanguages() => new(PreferredAudioLanguage, PreferredSubtitleLanguage,
        SecondaryAudioLanguage, SecondarySubtitleLanguage, UseForcedSubtitles);
}
