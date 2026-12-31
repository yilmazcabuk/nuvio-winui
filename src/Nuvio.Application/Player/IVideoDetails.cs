namespace Nuvio.Application.Player;

public readonly record struct VideoDetails(int Width, int Height, double FramesPerSecond, bool Hardware, bool HdrOutput);

/// <summary>On-demand information. Never include file paths, URLs or provider credentials in diagnostics.</summary>
public interface IVideoDetails
{
    VideoDetails? Details { get; }
}

public interface ILocalSeekPreview
{
    string? LocalVideoPath { get; }
}
