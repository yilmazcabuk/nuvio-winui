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
using Nuvio.Domain.Settings;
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
        DrawChapters(_player.Snapshot.Duration);
        if (ShellSession is { SeasonNumber: int season, EpisodeNumber: int episode } session)
        {
            // Catalog sessions include the code for history. It has a separate localized line here.
            var suffix = FormattableString.Invariant($" · S{season:00}E{episode:00}");
            MediaTitle.Text = session.Title.EndsWith(suffix, StringComparison.Ordinal)
                ? session.Title[..^suffix.Length] : session.Title;
            EpisodeCode.Text = UiStrings.Current.Format(LabelKey.ComposePlayerEpisodeCodeFull, season, episode);
        }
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
        // A host handoff can change next-episode permission between party panel refreshes.
        if (party?.Snapshot != null && (syncing != party.Synchronizing || displayedWait != _wait.Kind ||
            Next.IsEnabled != CanPlayNext))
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
        bool offerIntro = _custom.Intro != IntroMode.Disabled && inSegment && !loading;
        if (offerIntro && _custom.Intro == IntroMode.Automatic && party?.Snapshot == null && !_skippedIntro &&
            !_scrubbing && !_awaitingSeek && _seekAt == 0 && !state.IsPaused && !MenuOpen && _skip!.End <= state.Duration)
        {
            _skippedIntro = true;
            SeekTo(_skip.End.TotalSeconds);
        }
        _overlay.Update(now, !state.IsPaused, pinned, offerIntro && !_skippedIntro, !loading && GuideLabel.Text.Length > 0);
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
            var speed = $"{UiStrings.Current[LabelKey.ComposePlayerSpeed]} · {NumericText($"{_shownRate:0.##}×")}";
            AutomationProperties.SetName(Speed, speed);
            ToolTipService.SetToolTip(Speed, speed);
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
        TopBar.Visibility = Footer.Visibility = VisibleWhen(visible);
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
        TopBar.Margin = new Thickness(layout.Side, layout.Inset, layout.Side, 0);
        Footer.Margin = new Thickness(layout.Side, 0, layout.Side, layout.Inset);
        MediaTitle.FontSize = layout.Title;
        foreach (var button in Header.Children.OfType<Button>().Append(ClosePlayer))
        {
            button.Width = button.Height = layout.Button;
            button.CornerRadius = new(layout.Button / 2d);
        }
        CloseIcon.Width = CloseIcon.Height = ExpandIcon.Width = ExpandIcon.Height = RestoreIcon.Width = RestoreIcon.Height = layout.Icon;
        Header.Spacing = width > 440 ? 10 : 2;
        // In a regular window the native caption already provides the back action.
        var hasCaption = _window is { Presenter.Kind: AppWindowPresenterKind.Overlapped, TitleBar.ExtendsContentIntoTitleBar: true };
        Show(ClosePlayer, !hasCaption);
        Show(RecoveryBack, !hasCaption);
        Identity.Margin = new Thickness(hasCaption ? 0 : 14, 0, 14, 0);
        Show(LockPlayer, _compact);
        Show(PictureInPicture, _window != null && VisibleTool(PlayerTool.PictureInPicture));
        Show(External, _external != null && width >= 400 && VisibleTool(PlayerTool.External));
        ArrangePartyBar();

        bool narrow = width < 540 || layout.Short;
        Elapsed.FontSize = Clock.FontSize = narrow ? 12 : 14;
        Timeline.ColumnSpacing = narrow ? 10 : 16;
        Footer.RowSpacing = narrow ? 0 : 8;
        Show(Clock, width >= 280);
        Show(Elapsed, width >= 210);
        FitTransport(width - 2 * layout.Side, layout.Button, narrow);
        if (SeekBubble.Visibility == Visibility.Visible && (SeekTrack.ActualWidth < PreviewFrame.Width + 24 || PlayerStage.ActualHeight < 320))
            ResetThumbnail();
        PositionCaptions();
    }

    private void FitTransport(double width, double button, bool narrow)
    {
        // Equal side columns keep play centered, even when a source has extra actions.
        if (narrow) button = 34;
        foreach (Button tool in Tools.Children) tool.Width = tool.Height = button;
        Mute.Width = Mute.Height = Rewind.Width = Rewind.Height = Forward.Width = Forward.Height = button;
        PlayPause.Width = PlayPause.Height = narrow ? 40 : button + 10;
        Transport.Spacing = narrow ? 2 : 10;
        TransportGroup.Padding = narrow ? new Thickness(4, 3, 4, 3) : new Thickness(12, 6, 12, 6);
        VolumeGroup.Padding = ToolsGroup.Padding = new Thickness(narrow ? 3 : 5);
        // Oversized WinUI radii form ellipses. Match each capsule to its actual height.
        PlayPause.CornerRadius = new(PlayPause.Height / 2);
        TransportGroup.CornerRadius = new(PlayPause.Height / 2 + TransportGroup.Padding.Top + TransportGroup.BorderThickness.Top);
        VolumeGroup.CornerRadius = ToolsGroup.CornerRadius = new(button / 2 + ToolsGroup.Padding.Top + ToolsGroup.BorderThickness.Top);
        Tools.Spacing = narrow ? 0 : 2;
        bool rewind = width >= 230 && VisibleTool(PlayerTool.Rewind);
        bool forward = width >= 230 && VisibleTool(PlayerTool.Forward);
        Show(Rewind, rewind);
        Show(Forward, forward);
        double center = PlayPause.Width + 2 * (TransportGroup.Padding.Left + TransportGroup.BorderThickness.Left);
        if (rewind) center += button + Transport.Spacing;
        if (forward) center += button + Transport.Spacing;
        double side = (width - center) / 2 - (narrow ? 3 : 12);
        double inside = side - 2 * (ToolsGroup.Padding.Left + ToolsGroup.BorderThickness.Left);
        Show(VolumeTrack, VisibleTool(PlayerTool.Volume) && width >= 640 && inside >= button + VolumeTrack.Width + VolumeTrack.Margin.Right + 4);
        Show(VolumeGroup, VisibleTool(PlayerTool.Volume) && inside >= button);

        // Reserve Settings and keep the tools compact even on a very wide display.
        int capacity = (int)Math.Floor((inside + Tools.Spacing) / (button + Tools.Spacing));
        int slots = Math.Min(capacity, width >= 1200 ? 6 : 5) - 1;
        Next.IsEnabled = CanPlayNext;
        bool customOrder = _custom.ToolOrder != PlayerCustomization.DefaultOrder;
        foreach (var tool in _priority)
        {
            bool available = tool switch
            {
                PlayerTool.Next => _canPlayNext,
                PlayerTool.Chapters => _chapters.Count > 0,
                PlayerTool.Audio => _controls != null && (customOrder || width >= 1060),
                PlayerTool.Subtitles => _controls != null,
                PlayerTool.Sources => _changeSource != null && (customOrder || width >= 1200),
                PlayerTool.Speed => _controls != null && (customOrder || width >= 1320),
                PlayerTool.Resize => customOrder || width >= 1500,
                _ => true
            };
            bool visible = available && slots > 0 && VisibleTool(tool);
            Show(ToolButton(tool), visible);
            if (visible) slots--;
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
        ShortcutTip(PictureInPicture, label, _custom.Shortcuts.PictureInPicture, _compact);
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
