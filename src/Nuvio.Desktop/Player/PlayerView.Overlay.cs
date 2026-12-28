using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Nuvio.Application.Localization;
using Nuvio.Application.Player;
using Nuvio.Application.Player.Controls;
using global::Windows.UI.ViewManagement;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private readonly InputCursor _arrow = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
    private IReadOnlyList<PlayerChapter> _chapters = [];
    private PlayerSkip? _skip;
    private bool _compact;
    private bool _locked;
    private bool _restoreFullscreen;
    private double _shownRate;
    private bool _showPause = true;
    private long _nextMenuUpdate;
    private Storyboard? _loadingAnimation;

    internal void ConfigureOverlay(string? guide, IReadOnlyList<PlayerChapter> chapters, PlayerSkip? skip)
    {
        GuideLabel.Text = guide?.Trim() ?? "";
        _chapters = chapters.OrderBy(c => c.Start).ToArray();
        _skip = skip ?? PlayerSkip.Opening(_chapters);
        SkipLabel.Text = _skip?.Label ?? "";
    }

    private void AnimationsChanged(UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(() => { if (!_detached) UpdateMotion(); });

    private void UpdateMotion() => ApplyMotion(DesktopMotion.Enabled);

    private void ApplyMotion(bool systemAnimations)
    {
        _overlay.SystemAnimations = systemAnimations;
        Chrome.OpacityTransition = _overlay.Animate ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(160) } : null;
        ConfigureTransitions(_overlay.Animate);
        if (!_overlay.Animate)
        {
            _loadingAnimation?.Stop();
            _panelAnimation?.Stop();
        }
        LoadingRing.IsActive = _overlay.Animate && Opening.Visibility == Visibility.Visible;
        SkipProgress.Visibility = VisibleWhen(_overlay.Animate);
    }

    private void RefreshOverlays(PlaybackSnapshot state, long now)
    {
        bool loading = !state.IsReady;
        if (!loading && _chapters.Count == 0 && _controls?.Chapters is { Count: > 0 } chapters)
        {
            ConfigureOverlay(GuideLabel.Text, chapters, _skip);
            ArrangeControls();
        }
        if (loading != (Opening.Visibility == Visibility.Visible))
        {
            Opening.Visibility = VisibleWhen(loading);
            LoadingRing.IsActive = loading && _overlay.Animate;
        }
        string? text = loading ? UiStrings.Current[state.Duration > TimeSpan.Zero ? LabelKey.WindowsPreparingVideo : LabelKey.WindowsOpeningVideo] : null;
        if (text != null && LoadingLabel.Text != text) LoadingLabel.Text = text;
        if (_overlay.StartLoadingAnimation(text))
        {
            _loadingAnimation?.Stop();
            _loadingAnimation = FadeIn(LoadingLabel);
        }

        bool pinned = loading || MenuOpen || _scrubbing || _input.Holding || (!_showPause && state.IsPaused) ||
            FocusManager.GetFocusedElement(XamlRoot) is Control { FocusState: FocusState.Keyboard } control && control != this;
        bool inSegment = state.CanSeek && _skip != null && state.Position >= _skip.Start && state.Position < _skip.End;
        _overlay.Update(now, !state.IsPaused, pinned, inSegment && !loading, !loading && GuideLabel.Text.Length > 0);
        ApplyChrome();
        Show(PauseInfo, _overlay.ShowPauseInfo && !_compact);
        Show(Guide, _overlay.ShowGuide && !_compact && !MenuOpen);
        Show(SkipPrompt, _overlay.ShowSkip && !_locked && !MenuOpen);
        if (_overlay.ShowSkip && _overlay.Animate) SkipProgress.Value = _overlay.SkipProgress;
        if (_controls == null) return;
        SetCaption(PrimaryLine, PrimaryCaption, _controls.SubtitleText);
        SetCaption(SecondaryLine, SecondaryCaption, _controls.SecondarySubtitleText);
        if (_shownRate != _controls.Rate)
        {
            _shownRate = _controls.Rate;
            SpeedLabel.Text = $"{_shownRate:0.##}×";
            if (SpeedLabel.Visibility == Visibility.Visible) ArrangeControls();
        }
        if (MenuOpen && now >= _nextMenuUpdate)
        {
            _nextMenuUpdate = now + 250;
            RefreshTrackList();
            RefreshResolution();
        }
    }

    private static void SetCaption(Border line, TextBlock caption, string text)
    {
        if (caption.Text == text) return;
        caption.Text = text;
        Show(line, !string.IsNullOrWhiteSpace(text));
    }

    private static void Show(UIElement element, bool visible)
    {
        if (element.Visibility != VisibleWhen(visible)) element.Visibility = VisibleWhen(visible);
    }

    private void ApplyChrome()
    {
        bool visible = !_locked && _overlay.Visible;
        if (Chrome.IsHitTestVisible == visible) return;
        Chrome.IsHitTestVisible = visible;
        Chrome.Opacity = visible ? 1 : 0;
        Header.Visibility = Footer.Visibility = VisibleWhen(visible);
        if (!visible && !_locked) Focus(FocusState.Programmatic);
        ProtectedCursor = visible || _locked || SkipPrompt.Visibility == Visibility.Visible ? _arrow : null;
        PositionCaptions();
    }

    private void ChromeResized(object sender, SizeChangedEventArgs args) => PositionCaptions();

    private void PositionCaptions()
    {
        double bottom = _compact ? 6 : Math.Max(14, ActualHeight * .055);
        double top = 12;
        if (Chrome.IsHitTestVisible)
        {
            double gap = ActualHeight < 340 ? 4 : 12;
            bottom = Footer.ActualHeight + Footer.Margin.Bottom + gap;
            top = Header.ActualHeight + Header.Margin.Top + gap;
        }
        Captions.Margin = _topCaptions ? new Thickness(12, top, 12, 0)
            : new Thickness(12, 0, 12, bottom);
        SkipPrompt.Margin = new Thickness(10, 0, 16, bottom);
        ResizeCaptions();
    }

    private void SkipSegment(object sender, RoutedEventArgs args)
    {
        if (_skip != null) SeekTo(_skip.End.TotalSeconds);
    }

    private void ViewResized(object sender, SizeChangedEventArgs args) => ArrangeControls();

    private void ArrangeControls()
    {
        var width = ActualWidth;
        var layout = PlayerLayout.For(width, ActualHeight);
        bool compact = layout.Short || _compact;
        bool shallow = compact || ActualHeight < 480;
        int padding = compact ? 10 : width switch { >= 1440 => 28, >= 1024 => 22, >= 768 => 18, _ => 12 };
        int vertical = compact ? 6 : shallow || width < 768 ? 10 : 18;
        Header.Margin = new Thickness(0, Math.Min(28, layout.Inset), Math.Min(32, layout.Side), 0);
        Header.CornerRadius = new((layout.Button + 8) / 2);
        Footer.Margin = new Thickness(layout.Side, 0, layout.Side, shallow ? Math.Min(12, layout.Inset) : layout.Inset);
        FooterSurface.CornerRadius = new(compact ? 22 : width < 768 ? 26 : 36);
        MediaTitle.Margin = new(padding, vertical, padding, 0);
        SeekTrack.Margin = new(padding, compact ? vertical : 0, padding, 0);
        TransportRow.Margin = new(padding, shallow ? 0 : 6, padding, vertical);
        MediaTitle.MaxLines = shallow ? 1 : 2;
        MediaTitle.FontSize = layout.Title;
        foreach (Button button in HeaderActions.Children) button.Width = button.Height = layout.Button;
        CloseIcon.Width = CloseIcon.Height = ExpandIcon.Width = ExpandIcon.Height = RestoreIcon.Width = RestoreIcon.Height = layout.Icon;
        Clock.FontSize = width > 760 ? 17 : 12;
        Status.Spacing = width > 760 ? 18 : 4;
        Transport.Spacing = width > 1040 ? 8 : 0;
        // The player supplies its own exit controls only when the window caption is unavailable.
        var hasCaption = _window is { Presenter.Kind: AppWindowPresenterKind.Overlapped, TitleBar.ExtendsContentIntoTitleBar: true };
        Show(ClosePlayer, !hasCaption);
        Show(RecoveryBack, !hasCaption);
        Show(LockPlayer, _compact);
        Show(PictureInPicture, _window != null);
        Show(WatchParty, party != null && width >= 400);
        Show(External, _external != null && width >= 400);
        Show(Fullscreen, width >= 254);
        Show(Clock, width >= 252);
        Show(MediaTitle, !compact);
        Show(Resize, width >= 480);
        bool jumps = width >= 1330 || (width >= 1000 && _changeSource == null && _chapters.Count == 0);
        Show(Forward, jumps);
        Show(Rewind, jumps);
        Show(Next, _canPlayNext && width >= 450);
        Show(VolumeTrack, width >= 850);
        Show(Speed, _controls != null && width >= 635);
        Show(Audio, _controls != null && width >= 540);
        Show(Subtitles, _controls != null && width >= 390);
        Show(Sources, _changeSource != null && width >= 730);
        Show(Chapters, _chapters.Count > 0 && width >= 800);
        bool labels = width >= 1170 && (_chapters.Count == 0 || _changeSource == null || width >= 1310);
        Show(FitLabel, labels);
        Show(SpeedLabel, labels);
        Show(SubtitlesLabel, labels);
        Show(AudioLabel, labels);
        Show(SourcesLabel, labels);
        Show(ChaptersLabel, labels);
        double trackWidth = Math.Max(0, width - 2 * (layout.Side + padding));
        FitTransport(trackWidth, labels);
        Played.Width = trackWidth * SeekSlider.Value / SeekSlider.Maximum;
        PositionCaptions();
    }

    private void FitTransport(double width, bool labels)
    {
        // Long localized labels, long runtimes and larger accessibility text can exceed a nominal breakpoint.
        var available = new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity);
        bool Fits()
        {
            Transport.Measure(available);
            Status.Measure(available);
            double reserve = Clock.Visibility == Visibility.Visible ? Math.Max(0, Clock.FontSize * 10 - Clock.DesiredSize.Width) : 0;
            return Transport.DesiredSize.Width + Status.DesiredSize.Width + reserve <= width;
        }
        if (Fits()) return;
        if (labels)
        {
            foreach (var label in new[] { FitLabel, SpeedLabel, SubtitlesLabel, AudioLabel, SourcesLabel, ChaptersLabel })
                Show(label, false);
            if (Fits()) return;
        }
        foreach (var optional in new FrameworkElement[] { Chapters, Sources, Speed, Resize, Audio, VolumeTrack, Next, Subtitles, Clock })
        {
            if (optional.Visibility == Visibility.Collapsed) continue;
            Show(optional, false);
            if (Fits()) return;
        }
    }

    private void WindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!args.DidPresenterChange || _detached) return;
        IsFullscreen = sender.Presenter.Kind == AppWindowPresenterKind.FullScreen;
        _compact = sender.Presenter.Kind == AppWindowPresenterKind.CompactOverlay;
        if (!_compact && _locked) UnlockControls();
        var label = UiStrings.Current[_compact ? LabelKey.WindowsExitPip : LabelKey.ComposePlayerPictureInPicture];
        AutomationProperties.SetName(PictureInPicture, label);
        ToolTipService.SetToolTip(PictureInPicture, _compact ? $"{label} (P, Esc)" : $"{label} (P)");
        ArrangeControls();
    }

    private void ToggleFullscreen(object sender, RoutedEventArgs args) => ToggleFullscreen();

    private void ToggleFullscreen()
    {
        Reveal();
        if (_compact)
        {
            _restoreFullscreen = false;
            RestorePresenter();
        }
        IsFullscreen = !IsFullscreen;
        FullscreenRequested?.Invoke(this, EventArgs.Empty);
    }

    private void TogglePictureInPicture(object sender, RoutedEventArgs args) => ToggleCompact();

    private void ToggleCompact()
    {
        if (_window == null) return;
        Reveal();
        if (_compact) { RestorePresenter(); return; }
        _restoreFullscreen = IsFullscreen;
        try
        {
            _window.SetPresenter(AppWindowPresenterKind.CompactOverlay);
            _compact = true;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException)
        {
            ShowMessage(UiStrings.Current[LabelKey.WindowsPipUnavailable]);
        }
    }

    private void RestorePresenter()
    {
        _compact = false;
        IsFullscreen = _restoreFullscreen;
        _window?.SetPresenter(_restoreFullscreen ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
    }

    private void LockControls(object sender, RoutedEventArgs args)
    {
        CancelHold();
        _locked = true;
        ApplyChrome();
        UnlockPlayer.Visibility = Visibility.Visible;
        UnlockPlayer.Focus(FocusState.Keyboard);
    }

    private void UnlockControls(object sender, RoutedEventArgs args) => UnlockControls();

    private void UnlockControls()
    {
        if (!_locked) return;
        _locked = false;
        UnlockPlayer.Visibility = Visibility.Collapsed;
        Reveal();
        Focus(FocusState.Programmatic);
    }
}
