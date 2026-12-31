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
    private readonly PlaybackWait _wait = new();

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
        Show(LoadingRing, _overlay.Animate);
        LoadingRing.IsActive = _overlay.Animate && Opening.Visibility == Visibility.Visible;
        SkipProgress.Visibility = VisibleWhen(_overlay.Animate);
    }

    private void RefreshOverlays(PlaybackSnapshot state, long now)
    {
        bool waitingForHost = state.IsEnded && party?.Snapshot is { IsHost: false, Party.Media.MetaType: "series" };
        bool joining = PendingPartyPreview != null && state.IsReady;
        _wait.Update(state, now, joining || waitingForHost);
        if (party?.Snapshot != null && (syncing != party.Synchronizing || displayedWait != _wait.Kind))
            UpdatePartyStatus();
        bool loading = _wait.Kind != PlaybackDelayKind.None || joining || waitingForHost;
        bool offer = _wait.OfferRecovery && !_locked && !MenuOpen && (RetryRequested != null || _changeSource != null);
        if (StallActions.Visibility != VisibleWhen(offer))
        {
            bool focused = StallRetry.FocusState != FocusState.Unfocused || StallSources.FocusState != FocusState.Unfocused;
            Show(StallActions, offer);
            if (!offer && focused && !MenuOpen) Focus(FocusState.Programmatic);
        }
        if (offer)
        {
            Show(StallRetry, RetryRequested != null);
            Show(StallSources, _changeSource != null);
        }
        Opening.IsHitTestVisible = offer;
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
        string? text = loading ? UiStrings.Current[waitingForHost ? LabelKey.PartyWaitHost :
            joining ? LabelKey.PartyJoining :
            _wait.Kind == PlaybackDelayKind.Seeking ? LabelKey.WindowsSeeking :
            _wait.Kind == PlaybackDelayKind.Buffering ? LabelKey.PartyBuffering :
            state.Duration > TimeSpan.Zero ? LabelKey.WindowsPreparingVideo : LabelKey.WindowsOpeningVideo] : null;
        if (text != null && LoadingLabel.Text != text) LoadingLabel.Text = text;
        if (_overlay.StartLoadingAnimation(text))
        {
            _loadingAnimation?.Stop();
            _loadingAnimation = FadeIn(LoadingLabel);
        }

        bool pinned = loading || MenuOpen || _scrubbing || _input.Holding || (!_showPause && state.IsPaused) ||
            FocusManager.GetFocusedElement(XamlRoot) is Control { FocusState: FocusState.Keyboard } control &&
            control != this && !PartyHasFocus();
        bool inSegment = TransportAllowed && state.CanSeek && _skip != null && state.Position >= _skip.Start && state.Position < _skip.End;
        _overlay.Update(now, !state.IsPaused, pinned, inSegment && !loading, !loading && GuideLabel.Text.Length > 0);
        ApplyChrome();
        Show(PauseInfo, !loading && _overlay.ShowPauseInfo && !_compact && _subtitleMenu == null);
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
            RefreshAudioTracks();
            _subtitleMenu?.RefreshTracks();
            RefreshResolution();
            RefreshPlaybackInfo(now);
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
        if (!visible) ClearPreview();
        Chrome.Opacity = visible ? 1 : 0;
        Header.Visibility = Footer.Visibility = VisibleWhen(visible);
        ArrangePartyBar();
        if (!visible && !_locked && !PartyHasFocus()) Focus(FocusState.Programmatic);
        ProtectedCursor = visible || _locked || PartyOpen || LiveMic.Visibility == Visibility.Visible ||
            SkipPrompt.Visibility == Visibility.Visible ? _arrow : null;
        PositionCaptions();
    }

    private void OverlayResized(object sender, SizeChangedEventArgs args) => PositionCaptions();

    private void PositionCaptions()
    {
        double bottom = _compact ? 6 : Math.Max(14, PlayerStage.ActualHeight * .055);
        bool transport = Chrome.IsHitTestVisible && _subtitleMenu == null;
        if (transport) bottom = Math.Min(PlayerStage.ActualHeight * .46, Footer.ActualHeight + Footer.Margin.Bottom + 12);
        double inset = _subtitleMenu != null && PlayerStage.ActualWidth >= SubtitleCard.Width + 320 ? SubtitleCard.Width + 24 : 12;
        Captions.Margin = _topCaptions ? new Thickness(12, transport || PartyBar.ActualWidth > 0 ? 78 : 12, inset, 0)
            : new Thickness(12, 0, inset, bottom);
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
        var width = PlayerStage.ActualWidth;
        ArrangeSubtitleMenu();
        var layout = PlayerLayout.For(width, PlayerStage.ActualHeight);
        Header.Margin = new Thickness(0, layout.Inset, layout.Side, 0);
        Footer.Margin = new Thickness(layout.Side, 0, layout.Side, layout.Inset);
        MediaTitle.FontSize = layout.Title;
        foreach (Button button in Header.Children) button.Width = button.Height = layout.Button;
        CloseIcon.Width = CloseIcon.Height = ExpandIcon.Width = ExpandIcon.Height = RestoreIcon.Width = RestoreIcon.Height = layout.Icon;
        Clock.FontSize = width > 760 ? 18 : 12;
        Status.Spacing = width > 760 ? 18 : 4;
        Transport.Spacing = width > 1040 ? 6 : 0;
        Transport.HorizontalAlignment = FlowDirection == FlowDirection.RightToLeft
            ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        // Separate transport from track and source controls without adding more separators.
        Resize.Margin = new Thickness(width >= 980 ? 14 : 0, 0, 0, 0);
        Header.Spacing = width > 440 ? 10 : 2;
        // The player supplies its own exit controls only when the window caption is unavailable.
        var hasCaption = _window is { Presenter.Kind: AppWindowPresenterKind.Overlapped, TitleBar.ExtendsContentIntoTitleBar: true };
        Show(ClosePlayer, !hasCaption);
        Show(RecoveryBack, !hasCaption);
        Show(LockPlayer, _compact);
        Show(PictureInPicture, _window != null);
        Show(External, _external != null && width >= 400);
        Show(Fullscreen, width >= 254);
        ArrangePartyBar();
        Show(Clock, width >= 252);
        Show(MediaTitle, !layout.Short && !_compact);
        Show(Resize, width >= 480);
        bool jumps = width >= 940;
        Show(Forward, jumps);
        Show(Rewind, jumps);
        Show(Next, _canPlayNext && width >= 450);
        Next.IsEnabled = CanPlayNext;
        Show(VolumeTrack, width >= 850);
        Show(Speed, _controls != null && width >= 635);
        Show(Audio, _controls != null && width >= 540);
        Show(Subtitles, _controls != null && width >= 390);
        Show(Sources, _changeSource != null && width >= 730);
        Show(Chapters, _chapters.Count > 0 && width >= 800);
        bool labels = width >= 1170 && (_chapters.Count == 0 || _changeSource == null || width >= 1310);
        Show(FitLabel, false);
        Show(SpeedLabel, labels || _shownRate != 1 && width >= 900);
        Show(SubtitlesLabel, labels);
        Show(AudioLabel, labels);
        Show(SourcesLabel, labels);
        Show(ChaptersLabel, false);
        FitTransport(width - 2 * layout.Side, labels);
        Played.Width = Math.Max(0, width - 2 * layout.Side) * SeekSlider.Value / SeekSlider.Maximum;
        if (SeekBubble.Visibility == Visibility.Visible)
        {
            if (width < 230 || PlayerStage.ActualHeight < 320) ResetThumbnail();
            PositionPreview();
        }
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
            return Transport.DesiredSize.Width + Status.DesiredSize.Width <= width;
        }
        if (Fits()) return;
        if (labels)
        {
            foreach (var label in new[] { FitLabel, SpeedLabel, SubtitlesLabel, AudioLabel, SourcesLabel, ChaptersLabel })
                Show(label, false);
            if (Fits()) return;
        }
        foreach (var optional in new FrameworkElement[] { Chapters, Resize, Speed, Sources, VolumeTrack, Forward, Rewind, Audio, Next, Subtitles, Clock })
        {
            if (optional.Visibility == Visibility.Collapsed) continue;
            Show(optional, false);
            if (optional == Forward) Show(Rewind, false);
            if (Fits()) return;
        }
    }

    private void WindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!args.DidPresenterChange || _detached) return;
        IsFullscreen = sender.Presenter.Kind == AppWindowPresenterKind.FullScreen;
        _compact = sender.Presenter.Kind == AppWindowPresenterKind.CompactOverlay;
        if (_compact) HidePartyDock();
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
