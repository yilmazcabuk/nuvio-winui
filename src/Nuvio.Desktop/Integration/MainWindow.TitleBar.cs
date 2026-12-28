using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Nuvio.Desktop.Player;
using Windows.Graphics;

namespace Nuvio.Desktop;

/// <summary>Handle Back within the current view before returning to its parent.</summary>
internal interface IBackTarget
{
    bool CanGoBack => true;
    void GoBack();
}

public sealed partial class MainWindow
{
    private IBackTarget? BackTarget => (browser?.CurrentPage ?? Screen.Content) as IBackTarget;

    private void GoBack(object sender, RoutedEventArgs args)
    {
        if (Screen.IsEnabled && Overlay.IsEnabled && !lifetime.IsCancellationRequested &&
            BackTarget is { CanGoBack: true } target)
            target.GoBack();
    }

    private void TrackTitleBar(XamlRoot root)
    {
        var window = AppWindow;
        root.Changed += Resize;
        window.Changed += OnWindowChanged;
        Activated += (_, args) => TitleBarBack.Opacity =
            args.WindowActivationState == WindowActivationState.Deactivated ? .6 : 1;
        Closed += (_, _) =>
        {
            root.Changed -= Resize;
            window.Changed -= OnWindowChanged;
        };
        UpdateTitleBar();

        void Resize(XamlRoot sender, XamlRootChangedEventArgs args) => UpdateTitleBar();
        void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (args.DidPresenterChange) UpdateTitleBar();
        }
    }

    private void UpdateTitleBar()
    {
        if (lifetime.IsCancellationRequested || Root.XamlRoot is not { } root) return;
        var layout = (TitleBarLayout)Microsoft.UI.Xaml.Application.Current.Resources["TitleBarLayout"];
        var window = AppWindow;
        var bar = window.TitleBar;
        var scale = root.RasterizationScale;
        var caption = ExtendsContentIntoTitleBar && window.Presenter.Kind == AppWindowPresenterKind.Overlapped;
        // Fullscreen browsing still needs a way back. Video has its own auto-hiding controls.
        var visible = BackTarget is { CanGoBack: true } target && (caption || target is not PlayerView);
        var height = caption ? Math.Ceiling(bar.Height / scale) : visible ? TitleBarBack.Width : 0;
        layout.SetHeight(height);
        CaptionShade.Height = height * 2;
        TitleBarBack.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        TitleBarBack.Height = height;

        var rtl = Root.FlowDirection == FlowDirection.RightToLeft;
        var inset = caption ? (rtl ? bar.RightInset : bar.LeftInset) : 0;
        TitleBarBack.Margin = new Thickness(inset / scale, 0, 0, 0);
        if (!ExtendsContentIntoTitleBar) return;
        var input = InputNonClientPointerSource.GetForWindowId(window.Id);
        if (!caption || !visible || height == 0)
        {
            input.ClearRegionRects(NonClientRegionKind.Passthrough);
            return;
        }

        // Native hit testing uses physical pixels. Leave the rest of the caption draggable.
        var width = (int)Math.Round(TitleBarBack.Width * scale);
        var x = rtl ? Math.Max(0, (int)Math.Round(root.Size.Width * scale) - inset - width) : inset;
        input.SetRegionRects(NonClientRegionKind.Passthrough, [new RectInt32(x, 0, width, bar.Height)]);
    }
}
