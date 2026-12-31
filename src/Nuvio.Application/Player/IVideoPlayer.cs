namespace Nuvio.Application.Player;

/// <summary>Completion of a requested seek. A fresh sequence distinguishes repeats to the same time.</summary>
public readonly record struct SeekResult(long Sequence, TimeSpan Target, bool Succeeded);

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

    public bool IsSeekable { get; init; } = true;
    public bool IsBuffering { get; init; }
    public bool IsSeeking { get; init; }
    // Some decoders publish the requested position before presenting its frame.
    public bool CanReportProgress => IsReady && Error == null && !IsSeeking && !IsBuffering &&
        (LastSeek is not { Succeeded: false } rejected || rejected.Target != Position);
    public bool CanSeek => IsSeekable && IsReady && !IsEnded && Error == null && Duration > TimeSpan.Zero;
    public SeekResult? LastSeek { get; init; }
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
