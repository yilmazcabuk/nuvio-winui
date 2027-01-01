using System.Runtime.InteropServices;
using Microsoft.Graphics.Display;
using Microsoft.UI;
using Microsoft.UI.Windowing;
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
    private VideoLighting? lighting;
    private bool crop;
    private DispatcherTimer? previewTimer;
    private TrailerFrameSize? previewSize;
    private AppWindow? owner;
    private DisplayInformation? display;
    private nint handle;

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

    internal void UpdateLight(VideoAmbientFrame? sample, int intensity = 0, bool animate = false)
    {
        if (sample is not { } frame || crop || !IsLoaded) lighting?.Hide();
        else (lighting ??= new VideoLighting(this)).Update(frame, intensity, animate);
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
        if (owner == null && XamlRoot?.ContentIslandEnvironment?.AppWindowId is { Value: not 0 } id)
        {
            owner = AppWindow.GetFromWindowId(id);
            owner.Changed += OnWindowChanged;
            handle = Win32Interop.GetWindowFromWindowId(id);
            source.UpdateDisplay(handle);
            try
            {
                display = DisplayInformation.CreateForWindowId(id);
                display.AdvancedColorInfoChanged += OnColorChanged;
            }
            catch (COMException) { } // Advanced color reporting is optional on older Windows builds.
        }
        source.VisitOutput(panel.As<IPanelNative>().SetSwapChain);
        Resize();
    }

    private void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPositionChange || args.DidSizeChange || args.DidPresenterChange)
            source?.UpdateDisplay(handle);
    }

    private void OnColorChanged(DisplayInformation sender, object args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (sender == display) source?.UpdateDisplay(handle, true);
    });

    private void Clear()
    {
        if (lighting != null)
        {
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetElementChildVisual(this, null);
            lighting = null;
        }
        if (owner != null) owner.Changed -= OnWindowChanged;
        owner = null;
        if (display != null)
        {
            display.AdvancedColorInfoChanged -= OnColorChanged;
            display.Dispose();
            display = null;
        }
        handle = 0;
        panel.As<IPanelNative>().SetSwapChain(0);
    }

    private void Resize()
    {
        lighting?.Hide();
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
