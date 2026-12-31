using FlyleafLib;
using Nuvio.Application.Player;
using EnginePlayer = FlyleafLib.MediaPlayer.Player;

namespace Nuvio.Media.Player;

public sealed partial class FlyleafPlayer : IVideoAdjustments, IVideoDetails, ILocalSeekPreview
{
    string? ILocalSeekPreview.LocalVideoPath => Alignment.LocalAlignmentMedia.IsLocal(Source) ? Source : null;

    public VideoDetails? Details
    {
        get
        {
            lock (gate)
            {
                if (!ready || closing || engine is not { } active) return null;
                var video = active.Video;
                return new(video.Width, video.Height, video.FPS, video.HWAcceleration, active.Renderer.SwapChain.HDR);
            }
        }
    }

    private bool brightnessEdited;
    public float Brightness { get; private set; } = .5f;

    public void SetBrightness(float level)
    {
        if (float.IsFinite(level)) Post(p =>
        {
            // While dragging, render immediately and persist only the final applied level on release of this player.
            if (ApplyBrightness(p, Math.Clamp(level, 0, 1)) != null) brightnessEdited = true;
        });
    }

    private float? ApplyBrightness(EnginePlayer p, float level)
    {
        if (!p.Config.Video.FLFilters.TryGetValue(FLFilters.Brightness, out var filter) ||
            filter.Maximum <= filter.Minimum) return null;
        var range = filter.Maximum - filter.Minimum;
        filter.Value = filter.Minimum + (int)Math.Round(level * range);
        return Brightness = (filter.Value - filter.Minimum) / (float)range;
    }

    public bool HdrActive
    {
        get { lock (gate) return ready && engine?.Renderer.SwapChain.HDR == true; }
    }

    public bool SuperResolutionSupported
    {
        get { lock (gate) return ready && engine?.Renderer.SupportsNvidiaSuperResolution == true; }
    }

    public bool SuperResolutionRequested
    {
        get { lock (gate) return ready && engine?.Config.Video.SuperResolution == true; }
    }

    public bool SuperResolutionActive
    {
        get { lock (gate) return ready && engine?.Renderer.SuperResolution == true; }
    }

    public void SetSuperResolution(bool enabled) => Post(p =>
    {
        if (!enabled || p.Renderer.SupportsNvidiaSuperResolution)
            p.Config.Video.SuperResolution = enabled;
    });
}
