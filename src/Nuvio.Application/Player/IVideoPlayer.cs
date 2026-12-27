namespace Nuvio.Application.Player;

public readonly record struct PlaybackSnapshot(
    TimeSpan Position,
    TimeSpan Duration,
    bool IsReady,
    bool IsPaused,
    bool IsEnded,
    double Volume,
    string? Error)
{
    /// <summary>Language tag reported by the active audio track, when available.</summary>
    public string? AudioLanguage { get; init; }

    /// <summary>The player has reached a position explicitly requested after opening.</summary>
    public bool HasUserSeek { get; init; }
}

/// <summary>One media source, with transport controls independent of the window lifetime.</summary>
public interface IVideoPlayer : IDisposable, IAsyncDisposable
{
    int Width { get; }
    int Height { get; }
    PlaybackSnapshot Snapshot { get; }

    /// <summary>Copies the latest unconsumed frame as tightly packed, opaque BGRA8 pixels.</summary>
    bool TryCopyFrame(Span<byte> destination);

    void SetPaused(bool paused);
    void Seek(TimeSpan position);
    void SetVolume(double volume);
}
