namespace Nuvio.Application.Player;

/// <summary>Colors along one edge, in physical left-to-right or top-to-bottom order, in 0xRRGGBB.</summary>
public readonly record struct AmbientEdge(int Start, int Middle, int End);

/// <summary>Two opposing bars. Fraction is the share of the surface occupied by each bar.</summary>
public readonly record struct VideoAmbientFrame(bool Vertical, double Fraction, AmbientEdge First, AmbientEdge Last);

public interface IVideoAmbientSource
{
    /// <summary>Request a refresh and return the last available sample without waiting for the renderer.</summary>
    VideoAmbientFrame? PollAmbient();
}
