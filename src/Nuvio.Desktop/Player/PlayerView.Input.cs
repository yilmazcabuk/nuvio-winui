using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Player.Controls;
using global::Windows.Foundation;
using global::Windows.System;
using global::Windows.UI.Core;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private uint? _heldPointer;
    private Point _pressOrigin;
    private bool _boostPaused;
    private bool _scrubbing;
    private bool _pointerPreview;
    private bool _allowBoost = true;
    private Point? _lastMouse;

    private bool CanBoost => _allowBoost && _controls != null && party?.Snapshot == null && PendingPartyPreview == null;

    private void RevealControls(object sender, PointerRoutedEventArgs args)
    {
        // A touch can generate movement before Tapped. Only the press decides whether the first tap is consumed.
        if (args.Pointer.PointerDeviceType != PointerDeviceType.Touch)
        {
            var mouse = args.GetCurrentPoint(PlayerStage).Position;
            // Ignore subpixel noise from a stationary mouse after the controls fade away.
            if (_heldPointer == null && _lastMouse is { } previous &&
                Math.Abs(mouse.X - previous.X) < 2 && Math.Abs(mouse.Y - previous.Y) < 2) return;
            _lastMouse = mouse;
            Reveal();
        }
        if (_heldPointer != args.Pointer.PointerId) return;
        var point = args.GetCurrentPoint(Screen).Position;
        if (Math.Abs(point.X - _pressOrigin.X) > 10 || Math.Abs(point.Y - _pressOrigin.Y) > 10)
            CancelHold();
    }

    private void ControlsEntered(object sender, PointerRoutedEventArgs args)
    {
        _overlay.Hover = args.Pointer.PointerDeviceType != PointerDeviceType.Touch;
        Reveal();
    }

    private void ControlsExited(object sender, PointerRoutedEventArgs args)
    {
        _overlay.Hover = false;
        Reveal();
    }

    private void PressVideo(object sender, PointerRoutedEventArgs args)
    {
        if (_locked || _detached || Failed || MenuOpen) return;
        var point = args.GetCurrentPoint(Screen);
        if (!point.Properties.IsLeftButtonPressed) return;
        if (!BeginVideoPress(args.Pointer.PointerDeviceType == PointerDeviceType.Touch)) return;
        _pressOrigin = point.Position;
        _heldPointer = args.Pointer.PointerId;
        Screen.CapturePointer(args.Pointer);
    }

    private bool BeginVideoPress(bool touch)
    {
        bool hiddenTouch = !_overlay.Visible && touch;
        Focus(FocusState.Programmatic);
        Reveal();
        // If the first gesture has already expired between timer ticks, honor it before a fresh press.
        if (_input.TapPending) ApplyInput(_input.Tick(_overlay.Activity));
        return _input.Begin(PressTarget.Video, PlayerFocus.Surface, _overlay.Activity, _controls?.Rate ?? 1,
            CanBoost && !_compact, hiddenTouch);
    }

    private void ReleaseVideo(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerId != _heldPointer) return;
        _heldPointer = null;
        ApplyInput(_input.Release(PressTarget.Video));
        Screen.ReleasePointerCapture(args.Pointer);
    }

    private void CancelVideo(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerId == _heldPointer) CancelHold();
    }

    private void OnVideoTapped(object sender, TappedRoutedEventArgs args) => TapVideo();

    private void TapVideo()
    {
        if (_detached || Failed || _locked || _input.SuppressTap) return;
        Reveal();
        _input.Tap(_overlay.Activity, _system.DoubleClickTime);
    }

    private void OnVideoDoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        if (_input.DoubleTap() && !_detached && !Failed && !_locked && !MenuOpen) ToggleFullscreen();
    }

    private void CancelHold()
    {
        _heldPointer = null;
        ApplyInput(_input.Cancel());
    }

    private void ActivationChanged(InputActivationListener listener, InputActivationListenerActivationChangedEventArgs args)
    {
        if (!_detached && listener.State != InputActivationState.Activated) CancelHold();
    }

    private void FocusChanged(UIElement sender, LosingFocusEventArgs args)
    {
        if (!_detached && _input.Holding) CancelHold();
    }

    private void ApplyInput(InputCommand command)
    {
        switch (command)
        {
            case InputCommand.Toggle:
                TogglePlayback();
                break;
            case InputCommand.Boost when _controls != null:
                _boostPaused = _player.Snapshot.IsPaused;
                if (_boostPaused) TogglePlayback();
                _controls.SetRate(_custom.HoldSpeed);
                ShowMessage($"{_custom.HoldSpeed:0.##}×");
                _hideMessageAt = 0;
                break;
            case InputCommand.Restore when _controls != null:
                _controls.SetRate(_input.OriginalRate);
                if (_boostPaused && party?.Snapshot == null) _player.SetPaused(true);
                MessagePanel.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private void StartScrub(object sender, PointerRoutedEventArgs args)
    {
        if (_locked || !TransportAllowed || !_player.Snapshot.CanSeek) return;
        _scrubbing = true;
        Reveal();
        ShowSeekPreview(sender, args);
    }

    private void EndScrub(object sender, PointerRoutedEventArgs args)
    {
        if (!_scrubbing) return;
        _scrubbing = false;
        if (_seekAt != 0) _seekAt = Environment.TickCount64;
        if (SeekSlider.FocusState != FocusState.Keyboard) ClearPreview();
    }

    private void ShowSeekPreview(object sender, PointerRoutedEventArgs args)
    {
        if (SeekTrack.ActualWidth > 0)
            PreviewAt(args.GetCurrentPoint(SeekTrack).Position.X / SeekTrack.ActualWidth, fromPointer: true);
    }

    private void PreviewAt(double fraction, bool fromPointer = false)
    {
        double width = SeekTrack.ActualWidth;
        if (width <= 0 || !SeekSlider.IsEnabled) return;
        _pointerPreview = fromPointer && !_scrubbing;
        fraction = Math.Clamp(fraction, 0, 1);
        var preview = PlaybackOverlay.Preview(fraction, _player.Snapshot.Duration, _chapters);
        PreviewTime.Text = FormatTime((long)preview.Position.TotalSeconds);
        PreviewChapter.Text = preview.Chapter ?? "";
        PreviewChapter.Visibility = VisibleWhen(!string.IsNullOrEmpty(preview.Chapter));
        SeekPoint.Visibility = SeekBubble.Visibility = Visibility.Visible;
        _seekPoint.X = fraction * width - 8;
        SeekRail.Scale = Played.Scale = new(1, 1.6f, 1);
        previewFraction = fraction;
        RequestPreview(preview.Position);
        PositionPreview();
    }

    private void HideSeekPreview(object sender, PointerRoutedEventArgs args)
    {
        if (_scrubbing) return;
        if (SeekSlider.FocusState == FocusState.Keyboard) PreviewAt(SeekSlider.Value / SeekSlider.Maximum);
        else ClearPreview();
    }

    private void ClearPreview()
    {
        _pointerPreview = false;
        ResetThumbnail();
        SeekRail.Scale = Played.Scale = System.Numerics.Vector3.One;
        SeekPoint.Visibility = SeekBubble.Visibility = Visibility.Collapsed;
    }

    private static bool Down(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) != 0;

    private static bool Modified => Down(VirtualKey.Control) || Down(VirtualKey.Menu) ||
        Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows);

    private void WheelInput(object sender, PointerRoutedEventArgs args)
    {
        if (_detached || _locked || Failed) return;
        var point = args.GetCurrentPoint(SeekTrack);
        var props = point.Properties;
        if (props.MouseWheelDelta == 0) return;
        bool timeline = point.Position.X >= 0 && point.Position.X <= SeekTrack.ActualWidth &&
                        point.Position.Y >= 0 && point.Position.Y <= SeekTrack.ActualHeight;
        args.Handled = RouteWheel(timeline, Math.Sign(props.MouseWheelDelta), props.IsHorizontalMouseWheel,
            Down(VirtualKey.Shift), Modified);
    }

    private bool RouteWheel(bool timeline, int delta, bool horizontal, bool shift, bool modified)
    {
        var over = MenuOpen ? PlayerFocus.Menu : timeline ? PlayerFocus.Timeline : PlayerFocus.Surface;
        switch (PlaybackInput.Wheel(over, horizontal, shift, modified))
        {
            case InputCommand.Seek: Jump(delta * 5); break;
            case InputCommand.Volume: AdjustVolume(delta); break;
            default: return false;
        }
        return true;
    }

    private void AdjustVolume(int direction, bool sliderFocused = false) =>
        SetVolume(PlaybackInput.VolumeStep(_player.Snapshot.Volume, direction, sliderFocused));

    private PlayerFocus FocusTarget()
    {
        if (MenuOpen) return PlayerFocus.Menu;
        return FocusManager.GetFocusedElement(XamlRoot) switch
        {
            ButtonBase { FocusState: FocusState.Keyboard } => PlayerFocus.Button,
            Slider slider when ReferenceEquals(slider, VolumeSlider) => PlayerFocus.Volume,
            Slider slider when ReferenceEquals(slider, SeekSlider) => PlayerFocus.Timeline,
            _ => PlayerFocus.Surface
        };
    }

    private void ReleaseShortcut(object sender, KeyRoutedEventArgs args)
    {
        if (_detached || args.Key != VirtualKey.Space || !_input.Holding) return;
        ReleaseSpace();
        args.Handled = true;
    }

    private void ReleaseSpace() =>
        ApplyInput(Modified || MenuOpen ? _input.Cancel() : _input.Release(PressTarget.Space));

    private void HandleShortcut(object sender, KeyRoutedEventArgs args)
    {
        if (_detached) return;
        var key = args.OriginalKey is >= VirtualKey.GamepadA and <= VirtualKey.GamepadRightThumbstickLeft
            ? args.OriginalKey : args.Key;
        if (RouteKey(key, args.KeyStatus.WasKeyDown)) args.Handled = true;
    }

    public void GoBack()
    {
        if (_detached) return;
        CancelHold();
        if (_locked) UnlockControls();
        else if (MenuOpen) CloseMenu();
        else if (PartyOpen)
        {
            if (partyPanel?.CancelPrompt() != true) HidePartyDock();
        }
        else if (Failed) RequestBack();
        else if (_compact) RestorePresenter();
        else if (IsFullscreen) ToggleFullscreen();
        else RequestBack();
    }

    private bool RouteKey(VirtualKey key, bool repeat = false)
    {
        if (key is VirtualKey.Escape or VirtualKey.GamepadB or VirtualKey.GoBack)
        {
            if (PartyOpen && FocusManager.GetFocusedElement(XamlRoot) is ComboBox { IsDropDownOpen: true }) return false;
            if (!repeat) GoBack();
            return true;
        }
        if (_locked || MenuOpen || Failed) return false;
        if (Modified) { CancelHold(); return false; }
        if (key == VirtualKey.Tab || key is >= VirtualKey.GamepadA and <= VirtualKey.GamepadRightThumbstickLeft)
            Reveal();
        if (PartyHasFocus() || PartyShade.Visibility == Visibility.Visible) return false;
        var focus = FocusTarget();
        if (key == VirtualKey.Space)
        {
            if (focus == PlayerFocus.Button) return false;
            if (!repeat)
            {
                Reveal();
                _input.Begin(PressTarget.Space, focus, Environment.TickCount64, _controls?.Rate ?? 1, CanBoost);
            }
            return true;
        }
        if (repeat && key is not (VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down))
            return false;
        if (key is >= VirtualKey.A and <= VirtualKey.Z)
        {
            var index = _keys.IndexOf((char)key);
            if (index < 0) return false;
            key = (VirtualKey)Nuvio.Domain.Settings.PlayerShortcuts.Defaults[index];
        }
        switch (key)
        {
            case VirtualKey.F:
            case VirtualKey.F11:
            case VirtualKey.GamepadY: ToggleFullscreen(); break;
            case VirtualKey.P: ToggleCompact(); break;
            case VirtualKey.I: ShowPlaybackInfo(PlayerSettings); break;
            case VirtualKey.C when _controls != null: ShowSubtitles(Subtitles, new()); break;
            case VirtualKey.A when _controls != null: ShowAudio(Audio, new()); break;
            case VirtualKey.GamepadX when _controls != null: ShowSubtitles(Subtitles, new()); break;
            case VirtualKey.GamepadView when _controls != null: ShowAudio(Audio, new()); break;
            case VirtualKey.Home when focus is PlayerFocus.Surface or PlayerFocus.Timeline: SeekTo(0); break;
            case VirtualKey.GamepadMenu: ShowSettings(PlayerSettings, new RoutedEventArgs()); break;
            case VirtualKey.GamepadA when focus == PlayerFocus.Surface:
            case VirtualKey.K: TogglePlayback(); break;
            case VirtualKey.J:
            case VirtualKey.GamepadLeftShoulder: Jump(Down(VirtualKey.Shift) ? -1 : -_custom.BackSeconds); break;
            case VirtualKey.L:
            case VirtualKey.GamepadRightShoulder: Jump(Down(VirtualKey.Shift) ? 1 : _custom.ForwardSeconds); break;
            case VirtualKey.M: ToggleMute(); break;
            case VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down:
                int sign = key is VirtualKey.Left or VirtualKey.Down ? -1 : 1;
                if (PlaybackInput.Arrow(focus, key is VirtualKey.Up or VirtualKey.Down) == InputCommand.Volume)
                    AdjustVolume(sign, focus == PlayerFocus.Volume);
                else Jump(sign * (Down(VirtualKey.Shift) ? 1 : sign < 0 ? _custom.BackSeconds : _custom.ForwardSeconds));
                break;
            case >= VirtualKey.Number0 and <= VirtualKey.Number9:
                SeekTo(_player.Snapshot.Duration.TotalSeconds * ((int)key - (int)VirtualKey.Number0) / 10);
                break;
            default: return false;
        }
        return true;
    }
}

/// <summary>Prevent the WinUI slider from consuming a wheel tick before player routing.</summary>
public sealed class PlaybackSlider : Slider
{
    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e) { }
}
