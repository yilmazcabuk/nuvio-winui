using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Player;
using Nuvio.Application.Trailers;
using WinRT;

namespace Nuvio.Desktop.Player;

/// <summary>WinUI owns the panel. The media adapter owns its composition swap chain.</summary>
public sealed class VideoSurface : Grid
{
    private readonly SwapChainPanel panel = new();
    private IVideoSurface? source;
    private bool crop;
    private DispatcherTimer? previewTimer;
    private TrailerFrameSize? previewSize;

    public VideoSurface()
    {
        Children.Add(panel);
        panel.SizeChanged += (_, _) => Resize();
        panel.CompositionScaleChanged += (_, _) => Resize();
        Loaded += (_, _) => Bind();
        Unloaded += (_, _) => Clear();
    }

    internal void LimitPreviewSize()
    {
        previewTimer = new DispatcherTimer();
        previewTimer.Tick += (_, _) => { previewTimer.Stop(); Resize(); };
    }

    internal void Attach(IVideoPlayer player)
    {
        Detach();
        source = (IVideoSurface)player;
        source.OutputChanged += OutputChanged;
        Bind();
    }

    internal void SetFit(bool crop)
    {
        this.crop = crop;
        Resize();
    }

    internal void Detach()
    {
        if (source == null) return;
        previewTimer?.Stop();
        previewSize = null;
        source.OutputChanged -= OutputChanged;
        source = null;
        Clear();
    }

    private void OutputChanged() => DispatcherQueue.TryEnqueue(Bind);

    private void Bind()
    {
        if (!IsLoaded || source == null) return;
        source.VisitOutput(panel.As<IPanelNative>().SetSwapChain);
        Resize();
    }

    private void Clear() => panel.As<IPanelNative>().SetSwapChain(0);

    private void Resize()
    {
        if (!IsLoaded || source == null || panel.ActualWidth <= 0 || panel.ActualHeight <= 0) return;
        var x = panel.CompositionScaleX;
        var y = panel.CompositionScaleY;
        var width = (int)Math.Round(panel.ActualWidth * x);
        var height = (int)Math.Round(panel.ActualHeight * y);
        if (previewTimer != null)
        {
            long now = Environment.TickCount64;
            var next = TrailerFrameSize.Update(previewSize, width, height, now);
            if (next == null) return;
            var wait = next.Delay(previewSize != null, now);
            previewSize = next;
            previewTimer.Stop();
            if (wait > TimeSpan.Zero)
            {
                previewTimer.Interval = wait;
                previewTimer.Start();
                return;
            }
            (width, height) = (next.Width, next.Height);
            x = (float)(width / panel.ActualWidth);
            y = (float)(height / panel.ActualHeight);
        }
        source.Resize(width, height, x, y, crop);
    }

    // ISwapChainPanelNative from microsoft.ui.xaml.media.dxinterop.h.
    [ComImport, Guid("63aad0b8-7c24-40ff-85a8-640d944cc325"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPanelNative
    {
        void SetSwapChain(nint swapChain);
    }
}
