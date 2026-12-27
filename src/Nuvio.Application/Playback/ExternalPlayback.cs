using Nuvio.Domain.Library;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

public interface IVideoFileLauncher
{
    /// <summary>Return true on launch. Only a reporting player can deliver a subsequent final position.</summary>
    Task<bool> ChoosePlayerAsync(string path, Func<ExternalPosition, Task> onFinished);
}

public readonly record struct ExternalPosition(long PositionMs, long DurationMs, bool Ended = false);

/// <summary>A single handoff. Late results retain only the originating store, session and checkpoint.</summary>
public sealed class ExternalPlayback
{
    private readonly PlaybackSession session;
    private readonly Func<ExternalPosition, Task> write;
    private int opened;
    private int accepting;

    internal ExternalPlayback(PlaybackSession session, Func<ExternalPosition, Task> write)
    {
        this.session = session;
        this.write = write;
    }

    // Only user-selected local videos can leave Nuvio. Never forward expiring provider or server URLs.
    public static bool Available(PlaybackRequest request)
    {
        var path = request.Source;
        return !request.Session.IsCatalog && path == request.Session.VideoId && path == request.Session.ParentMetaId &&
            path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/' &&
            !path.AsSpan(2).Contains(':') && !path.Any(char.IsControl) && LocalVideo.SupportedExtensions.Any(
                extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<bool> OpenAsync(IVideoFileLauncher launcher)
    {
        if (Interlocked.Exchange(ref opened, 1) != 0) return false;
        var launched = await launcher.ChoosePlayerAsync(session.VideoId, FinishedAsync).ConfigureAwait(false);
        if (launched) Volatile.Write(ref accepting, 1);
        return launched;
    }

    private Task FinishedAsync(ExternalPosition result) =>
        Interlocked.Exchange(ref accepting, 0) == 1 ? write(result) : Task.CompletedTask;
}
