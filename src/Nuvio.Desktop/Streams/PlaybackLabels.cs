using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Domain.Streams;

namespace Nuvio.Desktop.Streams;

// Keep the action on Details and the selected episode in the stream picker in sync.
internal sealed class PlaybackLabels
{
    private readonly LibraryEntry entry;
    public bool IsSeries { get; }
    public bool CanOpen { get; }
    public Episode? ResumeEpisode { get; }
    public string Action { get; }
    private string ResumeText { get; } = "";

    public PlaybackLabels(LibraryEntry entry)
    {
        this.entry = entry;
        var type = entry.Title.CatalogType();
        IsSeries = type == "series";
        CanOpen = entry.File != null || type != null;
        Action = IsSeries && entry.File == null ? "" : UiStrings.Current[LabelKey.ActionPlay];
        if (entry.NextEpisode is { } next)
        {
            ResumeEpisode = next;
            Action = UiStrings.Current.Format(LabelKey.ContinueWatchingUpNextEpisode, next.Season, next.Number);
            return;
        }
        if (!entry.CanResume || entry.Progress is not { } progress) return;
        var at = Clock(progress.ResumePosition(0));
        if (IsSeries)
        {
            if (progress.Session is not { SeasonNumber: int season, EpisodeNumber: int number } ||
                string.IsNullOrWhiteSpace(progress.Session.VideoId)) return;
            ResumeEpisode = new Episode(progress.Session.VideoId, season, number, "");
            Action = $"Resume S{season} E{number} at {at}";
        }
        else Action = UiStrings.Current.Format(LabelKey.StreamsResumeFromTime, at);
        ResumeText = UiStrings.Current.Format(LabelKey.StreamsResumeFromTime, at);
    }

    public bool Watched(Episode episode) => entry.ProgressFor(episode) is { IsCompleted: true } or { Watched: not null };

    public double Percent(Episode? episode)
    {
        var progress = episode == null ? entry.Progress : entry.ProgressFor(episode);
        if (progress?.ProgressPercent is float percent) return Math.Clamp(percent, 0, 100);
        return progress is { DurationMs: > 0 }
            ? Math.Clamp(100d * progress.ResumePosition(0) / progress.DurationMs, 0, 100) : 0;
    }

    public string Status(Episode? episode)
    {
        if (episode == null) return ResumeText;
        var progress = entry.ProgressFor(episode);
        if (progress == null) return "";
        if (progress.IsCompleted) return UiStrings.Current[LabelKey.EpisodesCdWatched];
        var position = progress.ResumePosition(0);
        return position > 0 ? UiStrings.Current.Format(LabelKey.StreamsResumeFromTime, Clock(position)) : "";
    }

    public static string Clock(long milliseconds)
    {
        long seconds = milliseconds / 1000;
        return seconds >= 3600
            ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
            : $"{seconds / 60:00}:{seconds % 60:00}";
    }
}
