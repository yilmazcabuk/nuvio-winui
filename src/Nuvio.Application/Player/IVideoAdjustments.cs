namespace Nuvio.Application.Player;

/// <summary>Renderer-local options. Never change the desktop display or the graphics driver's global preferences.</summary>
public interface IVideoAdjustments
{
    float Brightness { get; }
    void SetBrightness(float level);
    bool HdrActive { get; }
    bool SuperResolutionSupported { get; }
    bool SuperResolutionRequested { get; }
    bool SuperResolutionActive { get; }
    void SetSuperResolution(bool enabled);
}
