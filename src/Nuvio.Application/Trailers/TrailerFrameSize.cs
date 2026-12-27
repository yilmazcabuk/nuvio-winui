namespace Nuvio.Application.Trailers;

/// <summary>Bound preview textures to 1080p. Keep displaying the old frame while the window is being dragged.</summary>
public sealed record TrailerFrameSize(int Width, int Height, long ChangedAt)
{
    public static TrailerFrameSize? Update(TrailerFrameSize? current, int width, int height, long now)
    {
        if (width < 2 || height < 2) return current;
        var ratio = Math.Min(1, Math.Min(1920d / width, 1080d / height));
        int w = Math.Max(2, (int)Math.Round(width * ratio)), h = Math.Max(2, (int)Math.Round(height * ratio));
        return current?.Width == w && current.Height == h ? current : new(w, h, now);
    }

    public TimeSpan Delay(bool initialized, long now) =>
        TimeSpan.FromMilliseconds(initialized ? Math.Clamp(120 - (now - ChangedAt), 0, 120) : 0);
}
