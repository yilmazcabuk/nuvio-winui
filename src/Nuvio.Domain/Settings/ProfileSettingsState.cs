namespace Nuvio.Domain.Settings;

[Flags]
public enum PreferenceFields : long
{
    None = 0,
    RotateFeatured = 1,
    RotationSeconds = 2,
    ShowContinueWatching = 4,
    StartFullscreen = 8,
    Sort = 16,
    Filter = 32,
    ColorTheme = 64,
    Amoled = 128,
    RecentSearchesEnabled = 256,
    PreferredAudioLanguage = 512,
    PreferredSubtitleLanguage = 1024,
    WatchStyle = 2048,
    WatchOrder = 4096,
    WatchAction = 8192,
    PreferFurthestEpisode = 16384,
    ShowUnairedNextUp = 32768,
    UseEpisodeThumbnails = 65536,
    BlurNextUp = 131072,
    ShowPremieres = 262144,
    ResumePromptOnLaunch = 524288,
    SecondaryAudioLanguage = 1048576,
    SecondarySubtitleLanguage = 2097152,
    UseForcedSubtitles = 4194304,
    DesktopNavigation = 8388608,
    HomeLayout = 16777216,
    DetailsLayout = 33554432,
    AmbientEnabled = 1L << 26,
    AmbientIntensity = 1L << 27,
    AmbientMotion = 1L << 28,
    AmbientPlayer = 1L << 29,
    AmbientHome = 1L << 30,
    AmbientDetails = 1L << 31,
    AmbientStreams = 1L << 32,
    AmbientBrowse = 1L << 33,
    AmbientOther = 1L << 34,
    Ambient = AmbientEnabled | AmbientIntensity | AmbientMotion | AmbientPlayer | AmbientHome |
        AmbientDetails | AmbientStreams | AmbientBrowse | AmbientOther,
    All = RotateFeatured | RotationSeconds | ShowContinueWatching | StartFullscreen | Sort | Filter |
        ColorTheme | DesktopNavigation | HomeLayout | DetailsLayout | Amoled | Ambient | RecentSearchesEnabled |
        PreferredAudioLanguage | PreferredSubtitleLanguage |
        WatchStyle | WatchOrder | WatchAction | PreferFurthestEpisode | ShowUnairedNextUp | UseEpisodeThumbnails |
        BlurNextUp | ShowPremieres | ResumePromptOnLaunch | SecondaryAudioLanguage | SecondarySubtitleLanguage | UseForcedSubtitles
}

public sealed record ProfileSettingsState(ProfileSettings Value, PreferenceFields Pending = PreferenceFields.None)
{
    public IReadOnlyList<string> LocalSearches { get; init; } = [];
    public NextUpVisibility NextUp { get; init; } = NextUpVisibility.Empty;

    // Earlier local-only files had no change mask. Keep their non-default choices on the first pull.
    public static ProfileSettingsState Restore(ProfileSettings value, PreferenceFields? pending) =>
        new(value, pending ?? Difference(new ProfileSettings(), value));

    public bool IsValid() => Value.IsValid() && (Pending & ~PreferenceFields.All) == 0 &&
        NextUpVisibility.Valid(NextUp.Hidden) && NextUpVisibility.Valid(NextUp.Pending);

    public ProfileSettingsState Edit(ProfileSettings original, ProfileSettings draft, bool syncEnabled)
    {
        // An open dialog may predate the last pull. Only apply the fields the user actually edited.
        var edits = Difference(original, draft);
        return this with
        {
            Value = Overlay(Value, draft, edits),
            Pending = syncEnabled ? Pending | edits : PreferenceFields.None
        };
    }

    public ProfileSettings Merge(ProfileSettings? remote) =>
        remote == null ? Value : Overlay(remote, Value, Pending);

    public ProfileSettingsState Acknowledge(ProfileSettingsState sent, ProfileSettings accepted)
    {
        // A save during the request can change a queued field or introduce a new one.
        var remaining = Pending & (~sent.Pending | Difference(sent.Value, Value));
        return this with { Value = Overlay(accepted, Value, remaining), Pending = remaining };
    }

    private static PreferenceFields Difference(ProfileSettings before, ProfileSettings after)
    {
        var result = Difference(before.Ambient, after.Ambient);
        if (before.RotateFeatured != after.RotateFeatured) result |= PreferenceFields.RotateFeatured;
        if (before.RotationSeconds != after.RotationSeconds) result |= PreferenceFields.RotationSeconds;
        if (before.ShowContinueWatching != after.ShowContinueWatching) result |= PreferenceFields.ShowContinueWatching;
        if (before.StartFullscreen != after.StartFullscreen) result |= PreferenceFields.StartFullscreen;
        if (before.Sort != after.Sort) result |= PreferenceFields.Sort;
        if (before.Filter != after.Filter) result |= PreferenceFields.Filter;
        if (before.ColorTheme != after.ColorTheme) result |= PreferenceFields.ColorTheme;
        if (before.DesktopNavigation != after.DesktopNavigation) result |= PreferenceFields.DesktopNavigation;
        if (before.HomeLayout != after.HomeLayout) result |= PreferenceFields.HomeLayout;
        if (before.DetailsLayout != after.DetailsLayout) result |= PreferenceFields.DetailsLayout;
        if (before.Amoled != after.Amoled) result |= PreferenceFields.Amoled;
        if (before.RecentSearchesEnabled != after.RecentSearchesEnabled) result |= PreferenceFields.RecentSearchesEnabled;
        if (before.PreferredAudioLanguage != after.PreferredAudioLanguage) result |= PreferenceFields.PreferredAudioLanguage;
        if (before.PreferredSubtitleLanguage != after.PreferredSubtitleLanguage) result |= PreferenceFields.PreferredSubtitleLanguage;
        if (before.SecondaryAudioLanguage != after.SecondaryAudioLanguage) result |= PreferenceFields.SecondaryAudioLanguage;
        if (before.UseForcedSubtitles != after.UseForcedSubtitles) result |= PreferenceFields.UseForcedSubtitles;
        if (before.SecondarySubtitleLanguage != after.SecondarySubtitleLanguage) result |= PreferenceFields.SecondarySubtitleLanguage;
        if (before.WatchStyle != after.WatchStyle) result |= PreferenceFields.WatchStyle;
        if (before.WatchOrder != after.WatchOrder) result |= PreferenceFields.WatchOrder;
        if (before.WatchAction != after.WatchAction) result |= PreferenceFields.WatchAction;
        if (before.PreferFurthestEpisode != after.PreferFurthestEpisode) result |= PreferenceFields.PreferFurthestEpisode;
        if (before.ShowUnairedNextUp != after.ShowUnairedNextUp) result |= PreferenceFields.ShowUnairedNextUp;
        if (before.UseEpisodeThumbnails != after.UseEpisodeThumbnails) result |= PreferenceFields.UseEpisodeThumbnails;
        if (before.BlurNextUp != after.BlurNextUp) result |= PreferenceFields.BlurNextUp;
        if (before.ShowPremieres != after.ShowPremieres) result |= PreferenceFields.ShowPremieres;
        if (before.ResumePromptOnLaunch != after.ResumePromptOnLaunch) result |= PreferenceFields.ResumePromptOnLaunch;
        return result;
    }

    private static PreferenceFields Difference(AmbientSettings before, AmbientSettings after)
    {
        var result = PreferenceFields.None;
        if (before.Enabled != after.Enabled) result |= PreferenceFields.AmbientEnabled;
        if (before.Intensity != after.Intensity) result |= PreferenceFields.AmbientIntensity;
        if (before.Motion != after.Motion) result |= PreferenceFields.AmbientMotion;
        if (before.Player != after.Player) result |= PreferenceFields.AmbientPlayer;
        if (before.Home != after.Home) result |= PreferenceFields.AmbientHome;
        if (before.Details != after.Details) result |= PreferenceFields.AmbientDetails;
        if (before.Streams != after.Streams) result |= PreferenceFields.AmbientStreams;
        if (before.Browse != after.Browse) result |= PreferenceFields.AmbientBrowse;
        if (before.Other != after.Other) result |= PreferenceFields.AmbientOther;
        return result;
    }

    private static AmbientSettings Overlay(AmbientSettings target, AmbientSettings source, PreferenceFields fields) =>
        (fields & PreferenceFields.Ambient) == 0 ? target : new(
            Enabled: fields.HasFlag(PreferenceFields.AmbientEnabled) ? source.Enabled : target.Enabled,
            Intensity: fields.HasFlag(PreferenceFields.AmbientIntensity) ? source.Intensity : target.Intensity,
            Motion: fields.HasFlag(PreferenceFields.AmbientMotion) ? source.Motion : target.Motion,
            Player: fields.HasFlag(PreferenceFields.AmbientPlayer) ? source.Player : target.Player,
            Home: fields.HasFlag(PreferenceFields.AmbientHome) ? source.Home : target.Home,
            Details: fields.HasFlag(PreferenceFields.AmbientDetails) ? source.Details : target.Details,
            Streams: fields.HasFlag(PreferenceFields.AmbientStreams) ? source.Streams : target.Streams,
            Browse: fields.HasFlag(PreferenceFields.AmbientBrowse) ? source.Browse : target.Browse,
            Other: fields.HasFlag(PreferenceFields.AmbientOther) ? source.Other : target.Other);

    private static ProfileSettings Overlay(ProfileSettings target, ProfileSettings source, PreferenceFields fields) =>
        target with
        {
            RotateFeatured = fields.HasFlag(PreferenceFields.RotateFeatured) ? source.RotateFeatured : target.RotateFeatured,
            RotationSeconds = fields.HasFlag(PreferenceFields.RotationSeconds) ? source.RotationSeconds : target.RotationSeconds,
            ShowContinueWatching = fields.HasFlag(PreferenceFields.ShowContinueWatching) ? source.ShowContinueWatching : target.ShowContinueWatching,
            StartFullscreen = fields.HasFlag(PreferenceFields.StartFullscreen) ? source.StartFullscreen : target.StartFullscreen,
            Sort = fields.HasFlag(PreferenceFields.Sort) ? source.Sort : target.Sort,
            Filter = fields.HasFlag(PreferenceFields.Filter) ? source.Filter : target.Filter,
            ColorTheme = fields.HasFlag(PreferenceFields.ColorTheme) ? source.ColorTheme : target.ColorTheme,
            DesktopNavigation = fields.HasFlag(PreferenceFields.DesktopNavigation) ? source.DesktopNavigation : target.DesktopNavigation,
            HomeLayout = fields.HasFlag(PreferenceFields.HomeLayout) ? source.HomeLayout : target.HomeLayout,
            DetailsLayout = fields.HasFlag(PreferenceFields.DetailsLayout) ? source.DetailsLayout : target.DetailsLayout,
            Ambient = Overlay(target.Ambient, source.Ambient, fields),
            Amoled = fields.HasFlag(PreferenceFields.Amoled) ? source.Amoled : target.Amoled,
            RecentSearchesEnabled = fields.HasFlag(PreferenceFields.RecentSearchesEnabled)
                ? source.RecentSearchesEnabled : target.RecentSearchesEnabled,
            PreferredAudioLanguage = fields.HasFlag(PreferenceFields.PreferredAudioLanguage)
                ? source.PreferredAudioLanguage : target.PreferredAudioLanguage,
            PreferredSubtitleLanguage = fields.HasFlag(PreferenceFields.PreferredSubtitleLanguage)
                ? source.PreferredSubtitleLanguage : target.PreferredSubtitleLanguage,
            SecondaryAudioLanguage = fields.HasFlag(PreferenceFields.SecondaryAudioLanguage)
                ? source.SecondaryAudioLanguage : target.SecondaryAudioLanguage,
            UseForcedSubtitles = fields.HasFlag(PreferenceFields.UseForcedSubtitles) ? source.UseForcedSubtitles : target.UseForcedSubtitles,
            SecondarySubtitleLanguage = fields.HasFlag(PreferenceFields.SecondarySubtitleLanguage)
                ? source.SecondarySubtitleLanguage : target.SecondarySubtitleLanguage,
            WatchStyle = fields.HasFlag(PreferenceFields.WatchStyle) ? source.WatchStyle : target.WatchStyle,
            WatchOrder = fields.HasFlag(PreferenceFields.WatchOrder) ? source.WatchOrder : target.WatchOrder,
            WatchAction = fields.HasFlag(PreferenceFields.WatchAction) ? source.WatchAction : target.WatchAction,
            PreferFurthestEpisode = fields.HasFlag(PreferenceFields.PreferFurthestEpisode)
                ? source.PreferFurthestEpisode : target.PreferFurthestEpisode,
            ShowUnairedNextUp = fields.HasFlag(PreferenceFields.ShowUnairedNextUp) ? source.ShowUnairedNextUp : target.ShowUnairedNextUp,
            UseEpisodeThumbnails = fields.HasFlag(PreferenceFields.UseEpisodeThumbnails)
                ? source.UseEpisodeThumbnails : target.UseEpisodeThumbnails,
            BlurNextUp = fields.HasFlag(PreferenceFields.BlurNextUp) ? source.BlurNextUp : target.BlurNextUp,
            ShowPremieres = fields.HasFlag(PreferenceFields.ShowPremieres) ? source.ShowPremieres : target.ShowPremieres,
            ResumePromptOnLaunch = fields.HasFlag(PreferenceFields.ResumePromptOnLaunch)
                ? source.ResumePromptOnLaunch : target.ResumePromptOnLaunch
        };
}
