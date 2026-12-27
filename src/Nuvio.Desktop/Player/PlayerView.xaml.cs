using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Application.Player;
using global::Windows.System;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView : UserControl
{
    private static readonly TimeSpan PlaybackInterval = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan IdleInterval = TimeSpan.FromMilliseconds(250);
    private readonly IVideoPlayer _player;
    private readonly WriteableBitmap _bitmap;
    private readonly Stream _bitmapStream;
    private readonly int _frameBytes;
    private readonly DispatcherTimer _timer = new() { Interval = PlaybackInterval };
    private readonly TranslateTransform _seekPoint = new();
    private readonly TranslateTransform _seekBubble = new() { Y = -31 };
    private readonly TranslateTransform _volumePoint = new();
    private byte[]? _staging;
    private bool _idle;
    private bool _detached;
    private bool _updating;
    private bool _overControls;
    private bool _remaining;
    private bool _hasPicture;
    private bool _fullscreen;
    private double _lastAudibleVolume = 100;
    private long _lastActivity;
    private long _tapAt;
    private long _hideMessageAt;
    private long _seekAt;
    private long _clockSeconds = -1;
    private long _durationSeconds = -1;
    private TimeSpan _requestedPosition;
    private PlaybackSnapshot? _previous;

    public event EventHandler? BackRequested;
    public event EventHandler? FullscreenRequested;
    public event EventHandler? Paused;
    internal event Action<PlaybackSnapshot>? Sample;
    internal event Action? PlaybackFailed;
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
            AutomationProperties.SetName(Fullscreen, value ? "Exit fullscreen" : "Enter fullscreen");
        }
    }

    public PlayerView(IVideoPlayer player, string title)
    {
        _player = player;
        _bitmap = new WriteableBitmap(player.Width, player.Height);
        _bitmapStream = _bitmap.PixelBuffer.AsStream();
        _frameBytes = checked(player.Width * player.Height * 4);
        InitializeComponent();
        if (!new global::Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
            Chrome.OpacityTransition = null;
        Video.Source = _bitmap;
        MediaTitle.Text = title;
        SeekPoint.RenderTransform = _seekPoint;
        SeekBubble.RenderTransform = _seekBubble;
        VolumePoint.RenderTransform = _volumePoint;
        _timer.Tick += RefreshPlayer;
    }

    private static Visibility VisibleWhen(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    private void ViewLoaded(object sender, RoutedEventArgs args)
    {
        if (_detached) return;
        Focus(FocusState.Programmatic);
        Reveal();
        _timer.Start();
    }

    public void Detach()
    {
        if (_detached) return;
        _detached = true;
        CloseParty();
        _timer.Stop();
        _timer.Tick -= RefreshPlayer;
        IsHitTestVisible = false;
        IsEnabled = false;
        Video.Source = null;
        _bitmapStream.Dispose();
    }

    private unsafe bool CopyFrame()
    {
        // WinRT normally exposes the bitmap memory directly. Only borrow it for this synchronous copy.
        if (_staging is null && _bitmapStream is UnmanagedMemoryStream memory &&
            memory.CanWrite && memory.CanSeek && memory.Length >= _frameBytes)
        {
            memory.Position = 0;
            byte* pixels = null;
            try { pixels = memory.PositionPointer; }
            catch (NotSupportedException) { } // SafeBuffer-backed streams do not expose their pointer.
            if (pixels != null)
            {
                bool copied = _player.TryCopyFrame(new Span<byte>(pixels, _frameBytes));
                GC.KeepAlive(memory);
                return copied;
            }
        }

        _staging ??= new byte[_frameBytes];
        if (!_player.TryCopyFrame(_staging)) return false;
        _bitmapStream.Position = 0;
        _bitmapStream.Write(_staging, 0, _staging.Length);
        return true;
    }

    private void RefreshPlayer(object? sender, object args)
    {
        if (_detached) return;
        var state = _player.Snapshot;
        if (state.IsReady && state.Error is null) Sample?.Invoke(state);
        if (state.IsEnded && state.Error == null)
        {
            RequestBack();
            return;
        }
        if (CopyFrame())
        {
            _bitmap.Invalidate();
            _hasPicture = true;
        }
        long now = Environment.TickCount64;
        if (_tapAt != 0 && now >= _tapAt)
        {
            _tapAt = 0;
            TogglePlayback();
        }
        if (_seekAt != 0 && now >= _seekAt)
        {
            _seekAt = 0;
            if (!TryPartyControl(position: (long)_requestedPosition.TotalMilliseconds))
            {
                Seeking?.Invoke();
                _player.Seek(_requestedPosition);
            }
        }
        if (_hideMessageAt != 0 && now >= _hideMessageAt)
        {
            _hideMessageAt = 0;
            MessagePanel.Visibility = Visibility.Collapsed;
        }

        if (state.Error != null)
        {
            LoadingRing.IsActive = false;
            Footer.Visibility = Visibility.Collapsed;
            Message.Text = $"Playback error\n{state.Error}";
            MessagePanel.Visibility = Visibility.Visible;
            Reveal();
            _timer.Stop();
            PlaybackFailed?.Invoke();
            return;
        }
        bool loading = !state.IsReady || !_hasPicture;
        if (LoadingRing.IsActive != loading) LoadingRing.IsActive = loading;
        SetIdle(state.IsPaused && !loading && _tapAt == 0 && _seekAt == 0 &&
            _hideMessageAt == 0 && now - _lastActivity >= 500);
        if (state.IsReady && !state.IsPaused && !_overControls && now - _lastActivity >= 3500 &&
            Chrome.IsHitTestVisible && FocusManager.GetFocusedElement(XamlRoot) is not Control { FocusState: FocusState.Keyboard })
        {
            Chrome.Opacity = 0;
            Chrome.IsHitTestVisible = false;
            Focus(FocusState.Programmatic);
        }
        if (_previous == state) return;
        _updating = true;
        try
        {
            if (_previous?.IsPaused != state.IsPaused)
            {
                PlayIcon.Visibility = VisibleWhen(state.IsPaused);
                PauseIcon.Visibility = VisibleWhen(!state.IsPaused);
                AutomationProperties.SetName(PlayPause, state.IsPaused ? "Play" : "Pause");
                if (state.IsPaused && _previous is { IsPaused: false })
                    Paused?.Invoke(this, EventArgs.Empty);
                Reveal();
            }
            if (_previous?.Volume != state.Volume)
            {
                VolumeSlider.Value = state.Volume;
                UpdateVolume(state.Volume);
            }
            if (_seekAt == 0)
            {
                SeekSlider.Value = state.Duration > TimeSpan.Zero
                    ? Math.Clamp(state.Position / state.Duration, 0, 1) * SeekSlider.Maximum : 0;
                UpdateClock(state.Position, state.Duration);
            }
            _previous = state;
        }
        finally
        {
            _updating = false;
        }
    }

    private void UpdateClock(TimeSpan position, TimeSpan duration)
    {
        var elapsed = (long)position.TotalSeconds;
        var total = (long)duration.TotalSeconds;
        if (elapsed == _clockSeconds && total == _durationSeconds) return;
        _clockSeconds = elapsed;
        _durationSeconds = total;
        Clock.Content = _remaining ? $"−{FormatTime(Math.Max(0, total - elapsed))}" : $"{FormatTime(elapsed)} / {FormatTime(total)}";
    }

    private static string FormatTime(long seconds) => seconds >= 3600
        ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
        : $"{seconds / 60:00}:{seconds % 60:00}";

    private void ToggleRemaining(object sender, RoutedEventArgs args)
    {
        _remaining = !_remaining;
        _clockSeconds = -1;
        var state = _player.Snapshot;
        UpdateClock(state.Position, state.Duration);
    }

    private void ViewResized(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        var (side, inset, title, button, icon) = width switch
        {
            >= 1440 => (28, 28, 28, 44, 26),
            >= 1024 => (24, 24, 24, 42, 24),
            >= 768 => (20, 20, 22, 38, 22),
            _ => (20, 16, 18, 38, 22)
        };
        Header.Margin = new Thickness(0, inset, side, 0);
        Footer.Margin = new Thickness(side, 0, side, inset);
        MediaTitle.FontSize = title;
        Fullscreen.Width = Fullscreen.Height = ClosePlayer.Width = ClosePlayer.Height = button;
        CloseIcon.Width = CloseIcon.Height = ExpandIcon.Width = ExpandIcon.Height = RestoreIcon.Width = RestoreIcon.Height = icon;
        Clock.FontSize = width > 760 ? 18 : 12;
        Status.Spacing = width > 760 ? 18 : 8;
        Transport.Spacing = width > 760 ? 10 : 2;
        Resize.Visibility = VisibleWhen(width >= 490);
        Forward.Visibility = Rewind.Visibility = VisibleWhen(width >= 380);
        VolumeTrack.Visibility = VisibleWhen(width >= 630);
        Played.Width = Math.Max(0, width - 2 * side) * SeekSlider.Value / SeekSlider.Maximum;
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
        SetIdle(false);
        _lastActivity = Environment.TickCount64;
        if (Chrome.IsHitTestVisible) return;
        Chrome.IsHitTestVisible = true;
        Chrome.Opacity = 1;
    }

    private void RevealControls(object sender, PointerRoutedEventArgs args) => Reveal();
    private void ControlsEntered(object sender, PointerRoutedEventArgs args) { _overControls = true; Reveal(); }
    private void ControlsExited(object sender, PointerRoutedEventArgs args) { _overControls = false; Reveal(); }

    private void SliderFocusChanged(object sender, RoutedEventArgs args)
    {
        var outline = ReferenceEquals(sender, SeekSlider) ? SeekOutline : VolumeOutline;
        outline.Visibility = VisibleWhen(((Slider)sender).FocusState == FocusState.Keyboard);
    }

    private void ShowMessage(string text)
    {
        SetIdle(false);
        Message.Text = text;
        MessagePanel.Visibility = Visibility.Visible;
        _hideMessageAt = Environment.TickCount64 + 900;
    }

    private void OnVideoTapped(object sender, TappedRoutedEventArgs args)
    {
        bool hidden = !Chrome.IsHitTestVisible;
        Reveal();
        Focus(FocusState.Programmatic);
        if (hidden && args.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch) return;
        _tapAt = _lastActivity + 220;
    }

    private void OnVideoDoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        _tapAt = 0;
        ToggleFullscreen();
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
        Video.Stretch = Video.Stretch == Stretch.Uniform ? Stretch.UniformToFill : Stretch.Uniform;
        ShowMessage(Video.Stretch == Stretch.Uniform ? "Fit" : "Fill");
    }

    private void ToggleFullscreen(object sender, RoutedEventArgs args) => ToggleFullscreen();
    private void ToggleFullscreen()
    {
        Reveal();
        IsFullscreen = !IsFullscreen;
        FullscreenRequested?.Invoke(this, EventArgs.Empty);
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

    private void SeekTo(double seconds)
    {
        var duration = _player.Snapshot.Duration;
        if (duration <= TimeSpan.Zero) return;
        Reveal();
        _requestedPosition = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, duration.TotalSeconds));
        _seekAt = Environment.TickCount64 + 60;
        UpdateClock(_requestedPosition, duration);
    }

    private void SeekChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        var ratio = args.NewValue / SeekSlider.Maximum;
        Played.Width = SeekTrack.ActualWidth * ratio;
        if (!_updating) SeekTo(ratio * _player.Snapshot.Duration.TotalSeconds);
    }

    private void ShowSeekPreview(object sender, PointerRoutedEventArgs args)
    {
        double width = SeekTrack.ActualWidth;
        if (width <= 0) return;
        double x = Math.Clamp(args.GetCurrentPoint(SeekTrack).Position.X, 0, width);
        PreviewTime.Text = FormatTime((long)(_player.Snapshot.Duration.TotalSeconds * x / width));
        SeekPoint.Visibility = SeekBubble.Visibility = Visibility.Visible;
        _seekPoint.X = x - 8;
        _seekBubble.X = Math.Clamp(x - SeekBubble.ActualWidth / 2, 0, Math.Max(0, width - SeekBubble.ActualWidth));
    }

    private void HideSeekPreview(object sender, PointerRoutedEventArgs args) =>
        SeekPoint.Visibility = SeekBubble.Visibility = Visibility.Collapsed;

    private void ToggleMute(object sender, RoutedEventArgs args) => ToggleMute();
    private void ToggleMute() => SetVolume(_player.Snapshot.Volume > 0 ? 0 : _lastAudibleVolume);

    private void AdjustVolume(object sender, PointerRoutedEventArgs args)
    {
        var input = args.GetCurrentPoint(this).Properties;
        if (input.IsHorizontalMouseWheel || input.MouseWheelDelta == 0) return;
        SetVolume(_player.Snapshot.Volume + Math.Sign(input.MouseWheelDelta) * 5);
        args.Handled = true;
    }

    private void SetVolume(double value)
    {
        Reveal();
        value = Math.Clamp(value, 0, VolumeSlider.Maximum);
        _player.SetVolume(value);
        ShowMessage(value == 0 ? "Muted" : $"Volume {value:0}%");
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
        AutomationProperties.SetName(Mute, volume > 0 ? "Mute" : "Unmute");
        _volumePoint.X = (VolumeTrack.Width - VolumePoint.Width) * volume / VolumeSlider.Maximum;
        VolumeFill.Width = _volumePoint.X + VolumePoint.Width / 2;
    }

    private void HandleShortcut(object sender, KeyRoutedEventArgs args)
    {
        if (_detached) return;
        if (args.Key == VirtualKey.Tab) { Reveal(); return; }
        if (args.Key == VirtualKey.Space && FocusManager.GetFocusedElement(XamlRoot) is Button { FocusState: FocusState.Keyboard })
            return;
        if (VolumeSlider.FocusState == FocusState.Keyboard && args.Key is VirtualKey.Left or VirtualKey.Right)
            return;
        if (args.KeyStatus.WasKeyDown && args.Key is VirtualKey.Space or VirtualKey.K or VirtualKey.F or VirtualKey.M or VirtualKey.F11)
            return;
        switch (args.Key)
        {
            case VirtualKey.Escape when IsFullscreen: ToggleFullscreen(); break;
            case VirtualKey.Escape: RequestBack(); break;
            case VirtualKey.F:
            case VirtualKey.F11: ToggleFullscreen(); break;
            case VirtualKey.Space:
            case VirtualKey.K: TogglePlayback(); break;
            case VirtualKey.J:
            case VirtualKey.Left: Jump(-10); break;
            case VirtualKey.L:
            case VirtualKey.Right: Jump(10); break;
            case VirtualKey.M: ToggleMute(); break;
            case VirtualKey.Up: SetVolume(_player.Snapshot.Volume + 5); break;
            case VirtualKey.Down: SetVolume(_player.Snapshot.Volume - 5); break;
            case >= VirtualKey.Number0 and <= VirtualKey.Number9:
                SeekTo(_player.Snapshot.Duration.TotalSeconds * ((int)args.Key - (int)VirtualKey.Number0) / 10);
                break;
            default: return;
        }
        args.Handled = true;
    }
}
