namespace Nuvio.Application.Player;

/// <summary>An optional composited display. A handle is borrowed only for the duration of the visitor.</summary>
public interface IVideoSurface
{
    event Action? OutputChanged;
    void VisitOutput(Action<nint> visitor);
    void UpdateDisplay(nint window, bool colorChanged = false) { }
    void Resize(int pixelWidth, int pixelHeight, float scaleX, float scaleY, bool crop);
}
