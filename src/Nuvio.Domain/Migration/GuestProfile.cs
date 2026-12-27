using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;

namespace Nuvio.Domain.Migration;

public sealed class MigrationException(string message) : Exception(message);

/// <summary>The offline subset shared by the Windows clients. Sync queues belong to their original stores.</summary>
public sealed record GuestProfile(int Slot, ProfileSettings Settings, IReadOnlyList<LibraryTitle> Titles,
    IReadOnlyList<PlaybackProgress> Progress)
{
    public void Validate()
    {
        if (Slot is < 1 or > 6 || !Settings.IsValid()) throw new MigrationException("Invalid profile or preferences.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var title in Titles)
        {
            if (title.CatalogType() == null || !Safe(title.ContentId) || !Safe(title.Name) || !ids.Add(title.ContentId))
                throw new MigrationException("Unsupported title or duplicate content ID. Keep the original copy.");
        }
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in Progress)
        {
            var item = row.Session;
            if (!item.IsCatalog || item.ProfileId != Slot || !Safe(row.ProgressKey) || !Safe(item.ParentMetaId) ||
                !Safe(item.VideoId) || !Safe(item.Title) || !keys.Add(row.ProgressKey) ||
                item.SeasonNumber.HasValue != item.EpisodeNumber.HasValue || item.SeasonNumber < 0 || item.EpisodeNumber < 0)
                throw new MigrationException("Unsupported playback identity or duplicate progress key. Keep the original copy.");
        }
    }

    // Preview playback history is JSON. Never copy a provider URL or a protected value into a display field.
    private static bool Safe(string value) => !string.IsNullOrWhiteSpace(value) &&
        !value.Contains("://", StringComparison.Ordinal) && !value.Contains("enc:dpapi:", StringComparison.OrdinalIgnoreCase);

    public bool SameReturnableSettings(GuestProfile other) =>
        Settings.Sort == other.Settings.Sort && Settings.ShowContinueWatching == other.Settings.ShowContinueWatching &&
        Settings.WatchStyle == other.Settings.WatchStyle && Settings.WatchOrder == other.Settings.WatchOrder &&
        Settings.WatchAction == other.Settings.WatchAction && Settings.PreferFurthestEpisode == other.Settings.PreferFurthestEpisode &&
        Settings.ShowUnairedNextUp == other.Settings.ShowUnairedNextUp &&
        Settings.UseEpisodeThumbnails == other.Settings.UseEpisodeThumbnails &&
        Settings.ShowPremieres == other.Settings.ShowPremieres && Settings.BlurNextUp == other.Settings.BlurNextUp &&
        Settings.ResumePromptOnLaunch == other.Settings.ResumePromptOnLaunch &&
        Settings.ColorTheme == other.Settings.ColorTheme && Settings.Amoled == other.Settings.Amoled &&
        Settings.RecentSearchesEnabled == other.Settings.RecentSearchesEnabled &&
        Settings.PreferredAudioLanguage == other.Settings.PreferredAudioLanguage &&
        Settings.PreferredSubtitleLanguage == other.Settings.PreferredSubtitleLanguage;

    public static LibrarySort Sort(string? token) => token switch
    {
        "ADDED_DESC" => LibrarySort.AddedDescending,
        "ADDED_ASC" => LibrarySort.AddedAscending,
        "TITLE_ASC" => LibrarySort.TitleAscending,
        "TITLE_DESC" => LibrarySort.TitleDescending,
        _ => LibrarySort.Default
    };

    public string SortToken() => Settings.Sort switch
    {
        LibrarySort.AddedDescending => "ADDED_DESC",
        LibrarySort.AddedAscending => "ADDED_ASC",
        LibrarySort.TitleAscending => "TITLE_ASC",
        LibrarySort.TitleDescending => "TITLE_DESC",
        _ => "DEFAULT"
    };
}
