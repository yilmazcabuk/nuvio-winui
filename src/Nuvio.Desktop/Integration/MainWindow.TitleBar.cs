using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Nuvio.Desktop.Home;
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
    private ITitleBarSearch? searchPage;
    private object? CurrentPage => browser?.CurrentPage ?? Screen.Content;
    private IBackTarget? BackTarget => CurrentPage as IBackTarget;
    private static TitleBarLayout Caption => (TitleBarLayout)Microsoft.UI.Xaml.Application.Current.Resources["TitleBarLayout"];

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
        Caption.DialogSearchChanged += UpdateTitleBar;
        Overlay.IsEnabledChanged += (_, _) => TitleBarSearch.IsEnabled = Overlay.IsEnabled;
        Activated += (_, args) =>
        {
            TitleBarBack.Opacity = TitleBarSearch.Opacity = TitleBarProfile.Opacity =
                args.WindowActivationState == WindowActivationState.Deactivated ? .6 : 1;
            if (Caption.DialogSearch is { } dialog) dialog.Field.Opacity = TitleBarSearch.Opacity;
        };
        Closed += (_, _) =>
        {
            root.Changed -= Resize;
            window.Changed -= OnWindowChanged;
            Caption.DialogSearchChanged -= UpdateTitleBar;
            if (searchPage != null) searchPage.SearchContextChanged -= UpdateTitleBar;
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
        var window = AppWindow;
        var bar = window.TitleBar;
        var scale = root.RasterizationScale;
        var caption = ExtendsContentIntoTitleBar && window.Presenter.Kind == AppWindowPresenterKind.Overlapped;
        var page = CurrentPage;
        var showBack = BackTarget is { CanGoBack: true } && (caption || page is not PlayerView);
        var profile = page is PlayerView ? null : (Screen.Content as HomeView)?.Avatar;
        var dialog = Caption.DialogSearch;
        var search = dialog?.Page ?? page as ITitleBarSearch;
        if (!ReferenceEquals(search, searchPage))
        {
            if (searchPage != null) searchPage.SearchContextChanged -= UpdateTitleBar;
            searchPage = search;
            if (search != null) search.SearchContextChanged += UpdateTitleBar;
        }

        // Fullscreen browsing keeps navigation. Video has its own auto-hiding controls.
        var height = caption ? Math.Ceiling(bar.Height / scale) : showBack || profile != null ? 48 : 0;
        Caption.SetHeight(height);
        CaptionShade.Height = height * 2;
        var rtl = Root.FlowDirection == FlowDirection.RightToLeft;
        var leading = caption ? (rtl ? bar.RightInset : bar.LeftInset) / scale : 0;
        var trailing = caption ? (rtl ? bar.LeftInset : bar.RightInset) / scale : 0;
        var width = root.Size.Width;
        var profileX = width - trailing - TitleBarProfile.Width;
        var showProfile = profile != null && profileX >= leading + (showBack ? TitleBarBack.Width : 0);
        TitleBarBack.Visibility = showBack ? Visibility.Visible : Visibility.Collapsed;
        TitleBarBack.Height = TitleBarProfile.Height = height;
        TitleBarBack.Margin = new Thickness(leading, 0, 0, 0);
        TitleBarProfile.Margin = new Thickness(0, 0, trailing, 0);
        TitleBarProfile.Visibility = showProfile ? Visibility.Visible : Visibility.Collapsed;
        if (!ReferenceEquals(TitleBarProfile.Content, profile)) TitleBarProfile.Content = profile;
        profile?.SetPage(page);

        var field = dialog?.Field ?? TitleBarSearch;
        if (dialog != null) TitleBarSearch.Visibility = Visibility.Collapsed;
        field.Opacity = TitleBarSearch.Opacity;
        field.SetTarget(search);
        var gap = width < 500 ? 8 : 16;
        var start = leading + (showBack ? TitleBarBack.Width : 0) + gap;
        var end = (showProfile ? profileX : width - trailing) - gap;
        var (x, fieldWidth) = TitleBarLayout.SearchBounds(width, start, end);
        var showSearch = !string.IsNullOrEmpty(search?.SearchPlaceholder) && fieldWidth >= 48;
        field.Visibility = showSearch ? Visibility.Visible : Visibility.Collapsed;
        field.Width = fieldWidth;
        var y = Math.Max(0, (height - 32) / 2);
        field.Margin = new Thickness(x, y, 0, 0);

        if (!ExtendsContentIntoTitleBar) return;
        var input = InputNonClientPointerSource.GetForWindowId(window.Id);
        if (!caption || height == 0)
        {
            input.ClearRegionRects(NonClientRegionKind.Passthrough);
            return;
        }

        // Only the three controls intercept pointer input. Empty space remains a native caption.
        var regions = new List<RectInt32>(3);
        if (showBack) Add(leading, 0, TitleBarBack.Width, height);
        if (showSearch) Add(x, y, fieldWidth, 32);
        if (showProfile) Add(profileX, 0, TitleBarProfile.Width, height);
        if (regions.Count == 0) input.ClearRegionRects(NonClientRegionKind.Passthrough);
        else input.SetRegionRects(NonClientRegionKind.Passthrough, regions.ToArray());

        void Add(double left, double top, double w, double h)
        {
            if (rtl) left = width - left - w;
            var px = (int)Math.Round(left * scale);
            var py = (int)Math.Round(top * scale);
            regions.Add(new RectInt32(px, py, (int)Math.Round((left + w) * scale) - px,
                Math.Min(bar.Height, (int)Math.Round((top + h) * scale)) - py));
        }
    }
}
