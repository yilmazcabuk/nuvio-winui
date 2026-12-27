using Nuvio.Application.Library;
using Nuvio.Domain.Streams;

namespace Nuvio.Desktop.Streams;

// Keep the action on Details and the selected episode in the stream picker in sync.
internal sealed class PlaybackLabels
{
    public bool IsSeries { get; }
    public bool CanOpen { get; }
    public Episode? ResumeEpisode { get; }
    public string Action { get; }
    public string ResumeText { get; } = "";

    public PlaybackLabels(LibraryEntry entry)
    {
        var type = entry.Title.ContentType;
        IsSeries = type.Equals("series", StringComparison.OrdinalIgnoreCase);
        CanOpen = entry.File != null || IsSeries || type.Equals("movie", StringComparison.OrdinalIgnoreCase);
        Action = IsSeries ? "Choose episode" : "Play";
        if (!entry.CanResume || entry.Progress is not { } progress) return;
        var at = Clock(progress.ResumePosition(0));
        if (IsSeries)
        {
            if (progress.Session is not { SeasonNumber: int season, EpisodeNumber: int number } ||
                string.IsNullOrWhiteSpace(progress.Session.VideoId)) return;
            ResumeEpisode = new Episode(progress.Session.VideoId, season, number, "");
            Action = $"Resume S{season} E{number} at {at}";
        }
        else Action = $"Resume at {at}";
        ResumeText = $"Resume at {at}";
    }

    public static string Clock(long milliseconds)
    {
        long seconds = milliseconds / 1000;
        return seconds >= 3600
            ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
            : $"{seconds / 60:00}:{seconds % 60:00}";
    }
}
