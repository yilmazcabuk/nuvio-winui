using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Desktop.Settings;
using global::Windows.System;
using global::Windows.UI.Core;
using global::Windows.UI.ViewManagement;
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

    // Page-specific preview handlers get first refusal (text editors, overlays and
    // player menus). This also covers focus on Profile, Back and the search field.
    private void WindowKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Handled || BackTarget?.CanGoBack != true || Caption.DialogSearch != null) return;
        if (args.Key != VirtualKey.GoBack && !(args.Key == VirtualKey.Left &&
            InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down))) return;
        if (VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Any(p => p.IsOpen && p.Child is not Microsoft.UI.Xaml.Controls.ToolTip))
            return;
        args.Handled = true;
        if (!args.KeyStatus.WasKeyDown) GoBack(sender, args);
    }

    private bool captionRefreshQueued;

    private void ScheduleCaptionRefresh()
    {
        if (captionRefreshQueued || lifetime.IsCancellationRequested) return;
        captionRefreshQueued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            captionRefreshQueued = false;
            UpdateTitleBar();
        });
    }

    private void TrackTitleBar(XamlRoot root)
    {
        var window = AppWindow;
        Root.KeyDown += WindowKeyDown;
        root.Changed += Resize;
        DesktopMotion.SystemSettings.TextScaleFactorChanged += TextScaleChanged;
        // Some desktop hosts expose the contrast flag but do not provide the event source.
        // The system color notification still refreshes the title bar on those hosts.
        var trackingContrast = false;
        try
        {
            ProfileAppearance.Contrast.HighContrastChanged += ContrastChanged;
            trackingContrast = true;
        }
        catch (System.Runtime.InteropServices.COMException ex) when (ex.HResult == unchecked((int)0x80070490)) { }
        DesktopMotion.SystemSettings.ColorValuesChanged += SystemColorsChanged;
        ApplyWindowColors();
        window.Changed += OnWindowChanged;
        Caption.DialogSearchChanged += UpdateTitleBar;
        Overlay.IsEnabledChanged += (_, _) => TitleBarSearch.IsEnabled = Overlay.IsEnabled;
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated) ScheduleCaptionRefresh();
            TitleBarBack.Opacity = TitleBarSearch.Opacity = TitleBarProfile.Opacity =
                args.WindowActivationState == WindowActivationState.Deactivated ? .6 : 1;
            if (Caption.DialogSearch is { } dialog) dialog.Field.Opacity = TitleBarSearch.Opacity;
        };
        Closed += (_, _) =>
        {
            root.Changed -= Resize;
            DesktopMotion.SystemSettings.TextScaleFactorChanged -= TextScaleChanged;
            if (trackingContrast) ProfileAppearance.Contrast.HighContrastChanged -= ContrastChanged;
            DesktopMotion.SystemSettings.ColorValuesChanged -= SystemColorsChanged;
            window.Changed -= OnWindowChanged;
            Caption.DialogSearchChanged -= UpdateTitleBar;
            if (searchPage != null) searchPage.SearchContextChanged -= UpdateTitleBar;
        };
        UpdateTitleBar();

        void ContrastChanged(AccessibilitySettings sender, object args) => DispatcherQueue.TryEnqueue(ApplyWindowColors);
        void SystemColorsChanged(UISettings sender, object args) => DispatcherQueue.TryEnqueue(ApplyWindowColors);
        void TextScaleChanged(UISettings sender, object args) => DispatcherQueue.TryEnqueue(() =>
        {
            if (lifetime.IsCancellationRequested) return;
            if (Screen.Content is HomeView home) home.RefreshTextScale();
            UpdateTitleBar();
        });
        void Resize(XamlRoot sender, XamlRootChangedEventArgs args) => UpdateTitleBar();
        void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (args.DidPresenterChange) UpdateTitleBar();
            if (args.DidPresenterChange || args.DidSizeChange || args.DidVisibilityChange || args.DidPositionChange)
                ScheduleCaptionRefresh();
        }
    }

    private readonly Brush? normalShade;
    private void ApplyWindowColors()
    {
        if (lifetime.IsCancellationRequested) return;
        if (Screen.Content is HomeView home) home.RefreshColors();
        else ProfileAppearance.Reset();
        if (!ExtendsContentIntoTitleBar) return;
        bool contrast = ProfileAppearance.Contrast.HighContrast;
        AppWindow.TitleBar.ButtonForegroundColor = contrast ? null : Microsoft.UI.Colors.White;
        AppWindow.TitleBar.ButtonInactiveForegroundColor = contrast ? null : Microsoft.UI.Colors.LightGray;
        CaptionShade.Background = contrast ? (Brush)Microsoft.UI.Xaml.Application.Current.Resources["Surface"] : normalShade;
        UpdateTitleBar();
    }

    // Typing the first character on Home opens Discover and makes Back visible.
    // Reserve its slot before typing so the focused field stays on the same row.
    internal static double SearchBackWidth(IBackTarget? page, double width) =>
        page is HomeView or { CanGoBack: true } ? width : 0;

    // A dialog takes over the search field. The page behind it still owns the
    // profile slot, including when the Home shortcut hides the normal editor.
    internal static (HomeView.HeaderSlot? Profile, bool ShowSearch) CaptionControls(object? page, ITitleBarSearch? search)
    {
        var slot = (page as HomeView)?.HeaderCommands;
        var shortcut = ReferenceEquals(page, search) && slot?.ShowSearchButton == true;
        return (slot, !shortcut && !string.IsNullOrEmpty(search?.SearchPlaceholder));
    }

    private void UpdateTitleBar()
    {
        if (lifetime.IsCancellationRequested || Root.XamlRoot is not { } root) return;
        var window = AppWindow;
        var bar = window.TitleBar;
        var scale = root.RasterizationScale;
        var caption = ExtendsContentIntoTitleBar && window.Presenter.Kind == AppWindowPresenterKind.Overlapped;
        if (caption && window.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized }) return;
        if (caption && !Caption.MeasureCaption(bar.LeftInset, bar.RightInset, bar.Height, scale) && Caption.Metrics.Height == 0)
        {
            TitleBarProfile.Visibility = TitleBarBack.Visibility = TitleBarSearch.Visibility = Visibility.Collapsed;
            return;
        }
        var metrics = Caption.Metrics;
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
        var height = caption ? metrics.Height : showBack || profile != null ? 48 : 0;
        var rtl = Root.FlowDirection == FlowDirection.RightToLeft;
        var leading = caption ? (rtl ? metrics.Right : metrics.Left) : 0;
        var trailing = caption ? (rtl ? metrics.Left : metrics.Right) : 0;
        var width = root.Size.Width;
        var profileX = width - trailing - TitleBarProfile.Width;
        var showProfile = profile != null && profileX >= leading + (showBack ? TitleBarBack.Width : 0);
        TitleBarBack.Visibility = showBack ? Visibility.Visible : Visibility.Collapsed;
        TitleBarBack.Height = TitleBarProfile.Height = height;
        TitleBarBack.Margin = new Thickness(leading, 0, 0, 0);
        TitleBarProfile.Visibility = showProfile ? Visibility.Visible : Visibility.Collapsed;
        if (!ReferenceEquals(TitleBarProfile.Content, profile)) TitleBarProfile.Content = profile;
        profile?.SetPage(page);

        var field = dialog?.Field ?? TitleBarSearch;
        if (dialog != null) TitleBarSearch.Visibility = Visibility.Collapsed;
        field.Opacity = TitleBarSearch.Opacity;
        field.SetTarget(search);
        var gap = width < 500 ? 8 : 16;
        var start = leading + SearchBackWidth(BackTarget, TitleBarBack.Width) + gap;
        var end = (showProfile ? profileX : width - trailing) - gap;
        var fieldHeight = TitleBarLayout.SearchHeight(DesktopMotion.SystemSettings.TextScaleFactor);
        var (x, y, fieldWidth, below) = TitleBarLayout.PlaceSearch(width, start, end, height, fieldHeight);
        // A sidebar always needs the editor. Base its fit on that prospective space,
        // independent of the current top bar's shortcut and the previous layout pass.
        var editorInset = below ? y + fieldHeight + 4 : height;
        if (page is HomeView home && dialog == null) home.SetSidebarAvailableHeight(root.Size.Height - editorInset);
        var (slot, showSearch) = CaptionControls(page, search);
        var inset = showSearch ? editorInset : height;
        TitleBarProfile.Margin = slot is { } header
            ? new Thickness(0, inset + header.CenterY - height / 2, header.ProfileInset, 0)
            : new Thickness(0, 0, trailing, 0);
        field.Visibility = showSearch ? Visibility.Visible : Visibility.Collapsed;
        field.Width = fieldWidth;
        field.Height = fieldHeight;
        field.Margin = new Thickness(x, y, 0, 0);
        Caption.SetHeight(inset);
        CaptionShade.Height = ProfileAppearance.Contrast.HighContrast ? inset : inset + height;

        if (!ExtendsContentIntoTitleBar) return;
        var input = InputNonClientPointerSource.GetForWindowId(window.Id);
        if (!caption || height == 0)
        {
            input.ClearRegionRects(NonClientRegionKind.Passthrough);
            return;
        }

        // The wide browsing row sits below the drag region and needs no passthrough rectangles.
        var regions = new List<RectInt32>(3);
        if (showBack) Add(leading, 0, TitleBarBack.Width, height);
        if (showSearch && !below) Add(x, y, fieldWidth, fieldHeight);
        if (slot == null && showProfile) Add(profileX, 0, TitleBarProfile.Width, height);
        if (regions.Count == 0) input.ClearRegionRects(NonClientRegionKind.Passthrough);
        else input.SetRegionRects(NonClientRegionKind.Passthrough, regions.ToArray());

        void Add(double left, double top, double w, double h)
        {
            if (rtl) left = width - left - w;
            var px = (int)Math.Round(left * scale);
            var py = (int)Math.Round(top * scale);
            regions.Add(new RectInt32(px, py, (int)Math.Round((left + w) * scale) - px,
                Math.Min((int)Math.Round(height * scale), (int)Math.Round((top + h) * scale)) - py));
        }
    }
}
