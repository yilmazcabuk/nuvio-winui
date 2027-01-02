using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Alignment;
using Nuvio.Application.Localization;
using Nuvio.Application.Player.Controls;
using Nuvio.Application.Player;
using global::Windows.UI.ViewManagement;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView : UserControl, IBackTarget
{
    private static readonly TimeSpan PlaybackInterval = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan IdleInterval = TimeSpan.FromMilliseconds(250);
    private readonly IVideoPlayer _player;
    private readonly AppWindow? _window;
    private readonly InputActivationListener? _activation;
    private readonly IPlaybackControls? _controls;
    private readonly SubtitleAlignment? _alignment;
    private readonly UISettings _system = new();
    private readonly PlaybackInput _input = new();
    private readonly PlaybackOverlay _overlay = new();
    private readonly DispatcherTimer _timer = new() { Interval = PlaybackInterval };
    private readonly TranslateTransform _seekPoint = new();
    private readonly TranslateTransform _seekBubble = new() { Y = -31 };
    private readonly TranslateTransform _volumePoint = new();
    private readonly SolidColorBrush _controlSurface = (SolidColorBrush)App.Current.Resources["PlayerControlsSurface"];
    private readonly GlassLight[] _glassLights;
    private readonly long _contrastToken;
    private bool _crop;
    private bool _idle;
    private bool _detached;
    private bool _updating;
    private bool _remaining = true;
    private bool _fullscreen;
    private double _lastAudibleVolume = 100;
    internal double LastAudibleVolume { get => _lastAudibleVolume; set => _lastAudibleVolume = value; }
    private long _hideMessageAt;
    private long _seekAt;
    private bool _awaitingSeek;
    private long _clockSeconds = -1;
    private long _durationSeconds = -1;
    private TimeSpan _requestedPosition;
    private PlaybackSnapshot? _previous;

    public event EventHandler? BackRequested;
    public event EventHandler? FullscreenRequested;
    public event EventHandler? Paused;
    internal event Action<PlaybackSnapshot>? Sample;
    internal event Action? PlaybackFailed;
    internal event Action? RetryRequested;
    internal bool ReturnsToStreams { get; set; }
    internal event Action? Seeking;
    public bool Failed => _player.Snapshot.Error != null;

    public bool IsFullscreen
    {
        get => _fullscreen;
        set
        {
            _fullscreen = value;
            ExpandIcon.Visibility = VisibleWhen(!value);
            RestoreIcon.Visibility = VisibleWhen(value);
            var label = UiStrings.Current[value ? LabelKey.ActionExitFullscreen : LabelKey.TrailerEnterFullscreen];
            AutomationProperties.SetName(Fullscreen, label);
            ToolTipService.SetToolTip(Fullscreen, value ? $"{label} (F, Esc)" : $"{label} (F)");
        }
    }

    public PlayerView(IVideoPlayer player, string title, AppWindow? window = null, SubtitleAlignment? alignment = null)
    {
        _player = player;
        _controls = player as IPlaybackControls;
        _window = window;
        _alignment = alignment;
        InitializeComponent();
        _contrastToken = _controlSurface.RegisterPropertyChangedCallback(SolidColorBrush.ColorProperty, (_, _) => ApplyContrastLayout());
        ApplyContrastLayout();
        UpdateSeekControls(player.Snapshot.CanSeek);
        Video.Attach(player);
        if (window != null)
        {
            _activation = InputActivationListener.GetForWindowId(window.Id);
            _activation.InputActivationChanged += ActivationChanged;
            window.Changed += WindowChanged;
        }
        Unloaded += ViewUnloaded;
        _glassLights = [
            GlassLight.Attach(VolumeGroup, allowed: () => _overlay.Animate),
            GlassLight.Attach(TransportGroup, allowed: () => _overlay.Animate),
            GlassLight.Attach(ToolsGroup, allowed: () => _overlay.Animate)
        ];
        RegisterButtonMotion();
        PlayerStage.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(WheelInput), true);
        SeekSlider.AddHandler(PointerPressedEvent, new PointerEventHandler(StartScrub), true);
        SeekSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler(EndScrub), true);
        SeekSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(EndScrub), true);
        MediaTitle.Text = PauseTitle.Text = title;
        SeekPoint.RenderTransform = _seekPoint;
        SeekBubble.RenderTransform = _seekBubble;
        VolumePoint.RenderTransform = _volumePoint;
        _timer.Tick += RefreshPlayer;
    }

    private static Visibility VisibleWhen(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    private void ViewLoaded(object sender, RoutedEventArgs args)
    {
        if (_detached) return;
        DesktopMotion.EffectsChanged += UpdateMotion;
        _windowActive = _activation == null || _activation.State == InputActivationState.Activated;
        UpdateMotion();
        Focus(FocusState.Programmatic);
        Reveal();
        _timer.Start();
    }

    private void ViewUnloaded(object sender, RoutedEventArgs args)
    {
        if (_detached) return;
        DesktopMotion.EffectsChanged -= UpdateMotion;
        ApplyMotion(false);
    }

    public void Detach()
    {
        if (_detached) return;
        CancelHold();
        _detached = true;
        ClearPreview();
        ApplyMotion(false);
        MonitorSpeech(false);
        CloseMenu();
        if (_activation != null) _activation.InputActivationChanged -= ActivationChanged;
        DesktopMotion.EffectsChanged -= UpdateMotion;
        _controlSurface.UnregisterPropertyChangedCallback(SolidColorBrush.ColorProperty, _contrastToken);
        if (_window != null) _window.Changed -= WindowChanged;
        if (_compact) RestorePresenter();
        CloseParty();
        _timer.Stop();
        _timer.Tick -= RefreshPlayer;
        IsHitTestVisible = false;
        IsEnabled = false;
        Video.Detach();
    }

    private void RefreshPlayer(object? sender, object args) => RenderFrame(Environment.TickCount64);

    private void RenderFrame(long now)
    {
        if (_detached) return;
        var state = _player.Snapshot;
        if (state.Error != null)
        {
            ShowRecovery(state.Error);
            return;
        }
        if (_speechMonitor != null && now >= _nextSpeechPoll) PollSpeech(state, now);
        if (state.IsReady) Sample?.Invoke(state);
        if (!state.IsEnded) offeredNext = false;
        else if (!StayForNextEpisode())
        {
            RequestBack();
            return;
        }
        if (!_locked && !MenuOpen) ApplyInput(_input.Tick(now));
        if (_previous?.CanSeek != state.CanSeek || PlayPause.IsEnabled != TransportAllowed)
            UpdateSeekControls(state.CanSeek);
        if (_awaitingSeek && state.LastSeek is { } result && _previous?.LastSeek?.Sequence != result.Sequence &&
            (long)_requestedPosition.TotalMilliseconds == (long)result.Target.TotalMilliseconds)
        {
            _awaitingSeek = false;
            // The decoder can land short of the requested time or reject it altogether.
            FrameworkElementAutomationPeer.CreatePeerForElement(SeekSlider)?.RaiseNotificationEvent(
                result.Succeeded ? AutomationNotificationKind.ActionCompleted : AutomationNotificationKind.ActionAborted,
                AutomationNotificationProcessing.MostRecent, PositionText(state.Position, state.Duration), "Nuvio.Seek");
        }
        if (!_scrubbing && _seekAt != 0 && now >= _seekAt)
        {
            _seekAt = 0;
            _timelineDirty = true;
            if (!TryPartyControl(position: (long)_requestedPosition.TotalMilliseconds))
            {
                Seeking?.Invoke();
                _player.Seek(_requestedPosition);
                _awaitingSeek = true;
            }
        }
        if (_hideMessageAt != 0 && now >= _hideMessageAt)
        {
            _hideMessageAt = 0;
            MessagePanel.Visibility = Visibility.Collapsed;
        }

        RefreshOverlays(state, now);
        SetIdle(state.IsPaused && state.IsReady && !_input.TapPending && _seekAt == 0 && !_input.Holding &&
            _hideMessageAt == 0 && now - _overlay.Activity >= 500);
        if (_previous == state && !_timelineDirty) return;
        _updating = true;
        try
        {
            if (_previous?.IsPaused != state.IsPaused)
            {
                PlayIcon.Visibility = VisibleWhen(state.IsPaused);
                PauseIcon.Visibility = VisibleWhen(!state.IsPaused);
                AutomationProperties.SetName(PlayPause, UiStrings.Current[state.IsPaused ? LabelKey.ActionPlay : LabelKey.ComposeActionPause]);
                if (state.IsPaused && _previous is { IsPaused: false })
                    Paused?.Invoke(this, EventArgs.Empty);
                Reveal();
            }
            if (_previous?.Volume != state.Volume)
            {
                VolumeSlider.Value = state.Volume;
                if (_compactVolume != null) _compactVolume.Value = state.Volume;
                UpdateVolume(state.Volume);
            }
            if (!_scrubbing && _seekAt == 0)
            {
                _timelineDirty = false;
                // UI Automation reads elapsed and total seconds. Only the visual progress bar needs subsecond ticks.
                SeekSlider.Maximum = Math.Max(1, Math.Ceiling(state.Duration.TotalSeconds));
                SeekSlider.Value = Math.Clamp(Math.Floor(state.Position.TotalSeconds), 0, SeekSlider.Maximum);
                SetProgress(state.Duration > TimeSpan.Zero ? state.Position / state.Duration : 0);
                UpdateClock(state.Position, state.Duration);
            }
            _previous = state;
        }
        finally
        {
            _updating = false;
        }
    }

    private void ShowRecovery(string error)
    {
        if (Recovery.Visibility == Visibility.Visible) return;
        _timer.Stop();
        _seekAt = 0;
        ClearPreview();
        StallActions.Visibility = Visibility.Collapsed;
        CancelHold();
        CloseMenu();
        UnlockControls();
        if (RetryRequested != null || _changeSource != null) SuspendParty();
        else CloseParty();
        LoadingRing.IsActive = false;
        foreach (var item in new UIElement[] { Chrome, TopBar, Footer, Opening, PauseInfo, Captions, SkipPrompt,
                     Guide, MessagePanel, PartyBar })
            item.Visibility = Visibility.Collapsed;
        ProtectedCursor = _arrow;
        FailureReason.Text = error;
        RetryPlayback.Visibility = VisibleWhen(RetryRequested != null);
        RecoverySources.Visibility = VisibleWhen(_changeSource != null);
        if (ReturnsToStreams)
            RecoveryBack.Content = $"{UiStrings.Current[LabelKey.ActionBack]} · {UiStrings.Current[LabelKey.ComposePlayerPanelStreams]}";
        Recovery.Visibility = Visibility.Visible;
        FocusRecovery();
        PlaybackFailed?.Invoke();
    }

    private void FocusRecovery()
    {
        if (RetryRequested != null) RetryPlayback.Focus(FocusState.Keyboard);
        else if (_changeSource != null) RecoverySources.Focus(FocusState.Keyboard);
        else if (RecoveryBack.Visibility == Visibility.Visible) RecoveryBack.Focus(FocusState.Keyboard);
        else Focus(FocusState.Programmatic);
    }

    private void RetryFailedPlayback(object sender, RoutedEventArgs args) => RetryRequested?.Invoke();

    private static string PositionText(TimeSpan position, TimeSpan duration) =>
        NumericText($"{FormatTime((long)position.TotalSeconds)} / {FormatTime((long)duration.TotalSeconds)}");

    private void UpdateClock(TimeSpan position, TimeSpan duration)
    {
        var elapsed = (long)position.TotalSeconds;
        var total = (long)duration.TotalSeconds;
        if (elapsed == _clockSeconds && total == _durationSeconds) return;
        var time = PositionText(position, duration);
        AutomationProperties.SetHelpText(Clock, time);
        AutomationProperties.SetHelpText(SeekSlider, time);
        if (_durationSeconds != total)
        {
            DrawChapters(duration);
            var action = _remaining ? $"{UiStrings.Current[LabelKey.WindowsPlaybackInfo]} · {NumericText(FormatTime(total))}"
                : UiStrings.Current[LabelKey.ComposePlayerShowRemainingTime];
            AutomationProperties.SetName(Clock, action);
            ToolTipService.SetToolTip(Clock, action);
        }
        _clockSeconds = elapsed;
        _durationSeconds = total;
        Elapsed.Text = FormatTime(elapsed);
        ClockText.Text = _remaining ? $"−{FormatTime(Math.Max(0, total - elapsed))}" : FormatTime(total);
    }

    private static string FormatTime(long seconds) => seconds >= 3600
        ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
        : $"{seconds / 60:00}:{seconds % 60:00}";

    private void ToggleRemaining(object sender, RoutedEventArgs args)
    {
        _remaining = !_remaining;
        _durationSeconds = -1;
        var state = _player.Snapshot;
        UpdateClock(state.Position, state.Duration);
    }

    private void SetIdle(bool idle)
    {
        if (_idle == idle) return;
        _idle = idle;
        bool running = _timer.IsEnabled;
        if (running) _timer.Stop();
        _timer.Interval = idle ? IdleInterval : PlaybackInterval;
        if (running) _timer.Start();
    }

    private void Reveal()
    {
        if (Recovery.Visibility == Visibility.Visible) return;
        SetIdle(false);
        _overlay.Reveal(Environment.TickCount64);
        ApplyChrome();
    }

    private void SliderFocusChanged(object sender, RoutedEventArgs args)
    {
        var outline = ReferenceEquals(sender, SeekSlider) ? SeekOutline : VolumeOutline;
        bool keyboard = ((Slider)sender).FocusState == FocusState.Keyboard;
        outline.Visibility = VisibleWhen(keyboard);
        if (ReferenceEquals(sender, SeekSlider))
        {
            if (keyboard) PreviewAt(SeekSlider.Value / SeekSlider.Maximum);
            else if (!_scrubbing) ClearPreview();
        }
    }

    private void ShowMessage(string text)
    {
        SetIdle(false);
        Message.Text = text;
        MessagePanel.Visibility = Visibility.Visible;
        _hideMessageAt = Environment.TickCount64 + 900;
    }

    private void TogglePlayback(object sender, RoutedEventArgs args) => TogglePlayback();
    private void TogglePlayback()
    {
        Reveal();
        var paused = !_player.Snapshot.IsPaused;
        if (!TryPartyControl(paused)) _player.SetPaused(paused);
    }

    private void ToggleFit(object sender, RoutedEventArgs args)
    {
        _crop = !_crop;
        Video.SetFit(_crop);
        ShowMessage(UiStrings.Current[_crop ? LabelKey.ComposePlayerResizeFill : LabelKey.ComposePlayerResizeFit]);
    }

    private void CloseClicked(object sender, RoutedEventArgs args) => RequestBack();
    private void RequestBack()
    {
        if (_detached) return;
        _timer.Stop();
        BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private void GoBackTen(object sender, RoutedEventArgs args) => Jump(-10);
    private void GoForwardTen(object sender, RoutedEventArgs args) => Jump(10);

    private void Jump(int seconds)
    {
        var state = _player.Snapshot;
        var start = _seekAt == 0 ? state.Position : _requestedPosition;
        SeekTo(start.TotalSeconds + seconds);
    }

    private bool _timelineDirty;
    private bool TransportAllowed => PendingPartyPreview == null &&
        (party?.Snapshot == null || (party.CanControl && !party.NeedsEpisodeSource));

    private void UpdateSeekControls(bool available)
    {
        PlayPause.IsEnabled = TransportAllowed;
        available &= TransportAllowed;
        Rewind.IsEnabled = Forward.IsEnabled = Chapters.IsEnabled = SeekSlider.IsEnabled = available;
        if (available) return;
        _timelineDirty |= _scrubbing || _seekAt != 0;
        _awaitingSeek = _scrubbing = false;
        _seekAt = 0;
        ClearPreview();
    }

    private void SeekTo(double seconds)
    {
        var state = _player.Snapshot;
        if (!state.CanSeek || PendingPartyPreview != null)
        {
            _timelineDirty = true;
            return;
        }
        if (!TransportAllowed)
        {
            _timelineDirty = true;
            TryPartyControl(position: (long)state.Position.TotalMilliseconds);
            return;
        }
        Reveal();
        _awaitingSeek = false;
        _requestedPosition = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, state.Duration.TotalSeconds));
        _seekAt = Environment.TickCount64 + 60;
    }

    private void TrackResized(object sender, SizeChangedEventArgs args)
    {
        if (_detached) return;
        SetProgress(SeekSlider.Value / SeekSlider.Maximum);
        DrawChapters(_player.Snapshot.Duration);
        if (SeekBubble.Visibility == Visibility.Visible)
        {
            _seekPoint.X = previewFraction * SeekTrack.ActualWidth - SeekPoint.Width / 2;
            PositionPreview();
        }
    }

    private void SetProgress(double ratio)
    {
        Played.Width = SeekTrack.ActualWidth * Math.Clamp(ratio, 0, 1);
        PlayheadOffset.X = Played.Width - Playhead.Width / 2;
    }

    private void DrawChapters(TimeSpan duration)
    {
        ChapterMarks.Children.Clear();
        if (duration <= TimeSpan.Zero) return;
        double last = 0;
        foreach (var chapter in _chapters)
        {
            double x = SeekTrack.ActualWidth * (chapter.Start / duration);
            if (x < last + 6 || x > SeekTrack.ActualWidth - 6) continue;
            var mark = new Border { Width = 2, Height = ChapterMarks.Height,
                Background = _controlSurface.Color.A == 0 ? Screen.Background : _controlSurface };
            Canvas.SetLeft(mark, x - 1);
            ChapterMarks.Children.Add(mark);
            last = x;
        }
    }

    private void SeekChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        var ratio = args.NewValue / SeekSlider.Maximum;
        SetProgress(ratio);
        if (!_updating) SeekTo(args.NewValue);
        // Playback ticks move the slider under a stationary pointer. Keep its chapter until exit or input.
        if (_updating && _pointerPreview) return;
        if (_scrubbing || SeekSlider.FocusState == FocusState.Keyboard) PreviewAt(ratio);
    }

    private void ToggleMute(object sender, RoutedEventArgs args) => ToggleMute();
    private void ToggleMute()
    {
        // A keyboard volume change can be newer than the last rendered slider value.
        var current = _player.Snapshot.Volume;
        if (current > 0) _lastAudibleVolume = current;
        SetVolume(current > 0 ? 0 : _lastAudibleVolume);
    }

    private void SetVolume(double value)
    {
        Reveal();
        value = Math.Clamp(value, 0, VolumeSlider.Maximum);
        _player.SetVolume(value);
        ShowMessage(value == 0 ? UiStrings.Current[LabelKey.ComposePlayerMuted] :
            UiStrings.Current.Format(LabelKey.ComposePlayerVolumeLevel, $"{value:0}%"));
    }

    private void VolumeChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        if (!_updating) SetVolume(args.NewValue);
        UpdateVolume(args.NewValue);
    }

    private void UpdateVolume(double volume)
    {
        if (volume > 0) _lastAudibleVolume = volume;
        VolumeIcon.Visibility = VisibleWhen(volume > 0);
        MutedIcon.Visibility = VisibleWhen(volume == 0);
        AutomationProperties.SetName(Mute, UiStrings.Current[volume > 0 ? LabelKey.ComposePlayerMute : LabelKey.ComposePlayerUnmute]);
        _volumePoint.X = (VolumeTrack.Width - VolumePoint.Width) * volume / VolumeSlider.Maximum;
        VolumeFill.Width = _volumePoint.X + VolumePoint.Width / 2;
    }

}
