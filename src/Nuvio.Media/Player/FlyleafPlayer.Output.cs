using Vortice.DXGI;
using EnginePlayer = FlyleafLib.MediaPlayer.Player;

namespace Nuvio.Media.Player;

public sealed partial class FlyleafPlayer
{
    private IDXGISwapChain2? output;
    private long lastFrame = -1;
    private (int Width, int Height, float X, float Y, bool Crop) layout;

    public event Action? OutputChanged;

    private void SetupOutput(EnginePlayer player)
    {
        var chain = player.Renderer.SwapChain;
        chain.SetupWinUI(next =>
        {
            lock (gate)
            {
                output?.Dispose();
                output = next;
                ambient = null;
                if (!closing) OutputChanged?.Invoke();
            }
        }, 0);
        chain.ResizeWinUI(Width, Height, 1, 1);
    }

    public void VisitOutput(Action<nint> visitor)
    {
        lock (gate)
            visitor(closing ? 0 : output?.NativePointer ?? 0);
    }

    public void UpdateDisplay(nint window, bool colorChanged = false) =>
        Post(p => p.Renderer.SwapChain.UpdateWinUIDisplay(window, colorChanged));

    public void Resize(int pixelWidth, int pixelHeight, float scaleX, float scaleY, bool crop)
    {
        if (pixelWidth <= 0 || pixelHeight <= 0 || scaleX <= 0 || scaleY <= 0) return;
        var next = (pixelWidth, pixelHeight, scaleX, scaleY, crop);
        lock (gate)
        {
            if (closing || layout == next) return;
            layout = next;
            ambient = null;
        }
        Post(player =>
        {
            lock (gate)
                if (layout != next) return;
            var renderer = player.Renderer;
            renderer.SwapChain.ResizeWinUI(pixelWidth, pixelHeight, scaleX, scaleY);
            var viewport = (double)pixelWidth / pixelHeight;
            var aspect = (double)player.Video.Width / Math.Max(1, player.Video.Height);
            renderer.Zoom = crop && aspect > 0 ? 100 * Math.Max(viewport / aspect, aspect / viewport) : 100;
        });
    }

    private void ReleaseOutput()
    {
        lock (gate)
        {
            output?.Dispose();
            output = null;
        }
    }
}
