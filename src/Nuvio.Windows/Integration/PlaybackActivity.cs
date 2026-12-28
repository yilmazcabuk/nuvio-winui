using System.Runtime.InteropServices;
using Nuvio.Application.Player;
using Nuvio.Domain.Playback;

namespace Nuvio.Windows.Integration;

/// <summary>Only presentation data may leave the player. Never carry a path, content ID or stream URL.</summary>
public sealed record PlaybackActivity(bool Ready, bool Playing, string Title, string? Episode, long Position, long Duration)
{
    public static PlaybackActivity Idle { get; } = new(false, false, "Browsing Nuvio", null, 0, 0);
    public bool CanSeek { get; init; }

    public static PlaybackActivity From(PlaybackSession? session, PlaybackSnapshot state)
    {
        if (session == null || !state.IsReady || state.Error != null || state.IsEnded) return Idle;
        var title = session.IsCatalog ? PublicName(session.Title) ?? "Video" : "Local video";
        string? episode = session is { IsCatalog: true, SeasonNumber: int season, EpisodeNumber: int number }
            ? $"S{season}, E{number}" : null;
        return new(true, !state.IsPaused, title, episode, Math.Max(0, (long)state.Position.TotalSeconds),
            Math.Max(0, (long)state.Duration.TotalSeconds)) { CanSeek = state.CanSeek };
    }

    public static PlaybackActivity Browsing(string? catalogTitle) =>
        PublicName(catalogTitle) is { } title ? Idle with { Title = Shorten("Viewing " + title, 128) } : Idle;

    private static string? PublicName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains("://", StringComparison.Ordinal) ||
            raw.Contains('\\') || raw.StartsWith('/') || raw.Any(char.IsControl)) return null;
        return Shorten(raw.Trim(), 128);
    }

    public static string Shorten(string value, int limit)
    {
        if (value.Length <= limit) return value;
        var count = char.IsHighSurrogate(value[limit - 2]) ? limit - 2 : limit - 1;
        return value[..count].TrimEnd() + "…";
    }

    public string TrayStatus => !Ready ? "Not playing" :
        (Playing ? "Playing: " : "Paused: ") + Shorten(Title, 40);
}

/// <summary>Windows associates the continuous request with its calling thread.
/// Update and dispose this object on the same window dispatcher.</summary>
public sealed class DisplayWake : IDisposable
{
    private const uint Continuous = 0x80000000, SystemRequired = 1, DisplayRequired = 2;
    private readonly Func<uint, uint> request;
    private uint applied = Continuous;

    public DisplayWake(Func<uint, uint>? request = null) => this.request = request ?? SetThreadExecutionState;

    public void Update(PlaybackActivity state, bool windowVisible = true, bool minimized = false)
    {
        // Hidden playback can still need audio and network activity. Only visible video needs the display.
        uint flags = Continuous;
        if (state.Playing) flags |= SystemRequired | (windowVisible && !minimized ? DisplayRequired : 0);
        if (flags != applied && request(flags) != 0) applied = flags;
    }

    public void Dispose() => Update(PlaybackActivity.Idle);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint SetThreadExecutionState(uint flags);
}
