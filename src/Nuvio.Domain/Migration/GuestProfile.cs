using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;

namespace Nuvio.Domain.Migration;

public sealed class MigrationException(string message) : Exception(message);

public sealed record GuestWatch(WatchedItem Item, string? VideoId);

/// <summary>The offline subset shared by the Windows clients. Sync queues belong to their original stores.</summary>
public sealed record GuestProfile(int Slot, ProfileSettings Settings, IReadOnlyList<LibraryTitle> Titles,
    IReadOnlyList<PlaybackProgress> Progress)
{
    public GuestProfile WithWatchedItems(IEnumerable<GuestWatch> source)
    {
        var marks = new Dictionary<HistoryIdentity, GuestWatch>();
        foreach (var mark in source)
        {
            var item = mark.Item;
            var identity = HistoryIdentity.ForCatalog(item.ContentType, item.ContentId, item.Season, item.Episode);
            // Whole series and other content types are not individual watch records in WinUI.
            if (identity == null && item.Season == null && item.Episode == null &&
                item.ContentType.Trim().ToLowerInvariant() is not ("movie" or "film")) continue;
            if (identity == null || !Safe(item.ContentId) || !Safe(item.Title) || item.WatchedAt < 0 ||
                mark.VideoId is { Length: > 0 } video && !Safe(video) || !marks.TryAdd(identity.Value, mark))
                throw new MigrationException("Unsupported or duplicate watched identity. Keep the original copy.");
        }
        if (marks.Count == 0) return this;

        try
        {
            // Use the same replay and compact UTC timestamp rules as a watched snapshot. Never
            // run a playback completion command or persist a cursor, revision or remote account.
            var merge = new HistoryMerge(HistoryState.FromLocal(Progress), Slot);
            merge.ReplaceWatched(marks.Values.Select(watch => watch.Item).ToArray());
            var rows = merge.Finish(new(0, 0)).Rows;
            var original = Progress.ToDictionary(row => HistoryIdentity.Of(row.Session));
            var projected = rows.Select(row =>
            {
                var value = row.Value;
                var id = HistoryIdentity.Of(value.Session);
                if (original.TryGetValue(id, out var previous))
                    return value with { Session = previous.Session, HistoryOnly = previous.HistoryOnly };
                // Only standalone marks need a video ID from the watched store.
                return marks[id].VideoId is { Length: > 0 } video
                    ? value with { Session = value.Session with { VideoId = video } }
                    : value;
            });
            return this with { Progress = projected.ToArray() };
        }
        catch (HistoryConflictException)
        {
            throw new MigrationException("A watched identity conflicts with another playback entry.");
        }
    }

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
        Settings.DesktopNavigation == other.Settings.DesktopNavigation &&
        Settings.RecentSearchesEnabled == other.Settings.RecentSearchesEnabled &&
        Settings.PreferredAudioLanguage == other.Settings.PreferredAudioLanguage &&
        Settings.PreferredSubtitleLanguage == other.Settings.PreferredSubtitleLanguage &&
        Settings.SecondaryAudioLanguage == other.Settings.SecondaryAudioLanguage &&
        Settings.SecondarySubtitleLanguage == other.Settings.SecondarySubtitleLanguage &&
        Settings.UseForcedSubtitles == other.Settings.UseForcedSubtitles;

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
