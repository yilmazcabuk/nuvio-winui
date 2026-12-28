namespace Nuvio.Application.Player.Controls;

public enum PressTarget { Space, Video }
public enum PlayerFocus { Surface, Button, Volume, Timeline, Menu }
public enum InputCommand { Ignore, Toggle, Boost, Restore, Volume, Seek }

/// <summary>The adapter supplies monotonic milliseconds for both keyboard and pointer gestures.</summary>
public sealed class PlaybackInput
{
    private PressTarget? pressed;
    private long started;
    private long? toggleAfter;
    private bool boostAllowed;
    private bool boosting;
    public double OriginalRate { get; private set; }
    public bool Holding => pressed != null;
    public bool SuppressTap { get; private set; }
    public bool TapPending => toggleAfter.HasValue;

    public static InputCommand Wheel(PlayerFocus over, bool horizontal, bool shift, bool modified)
    {
        if (modified || over == PlayerFocus.Menu) return InputCommand.Ignore;
        if (shift || over == PlayerFocus.Timeline) return InputCommand.Seek;
        return horizontal ? InputCommand.Ignore : InputCommand.Volume;
    }

    public static InputCommand Arrow(PlayerFocus focus, bool vertical) => focus switch
    {
        PlayerFocus.Menu => InputCommand.Ignore,
        PlayerFocus.Volume => InputCommand.Volume,
        _ => vertical ? InputCommand.Volume : InputCommand.Seek
    };

    // A global shortcut cannot accidentally enable boost. A focused volume control must
    // support both directions across its full advertised range, including boosted values.
    public static double VolumeStep(double current, int direction, bool sliderFocused) =>
        Math.Clamp(current + direction * 5, 0, sliderFocused ? 150 : Math.Max(100, current));

    public void Tap(long now, uint doubleClickTime)
    {
        if (!SuppressTap) toggleAfter = now + doubleClickTime;
    }

    public bool DoubleTap()
    {
        toggleAfter = null;
        return !SuppressTap;
    }

    public bool Begin(PressTarget target, PlayerFocus focus, long now, double rate,
        bool canBoost, bool firstTouch = false)
    {
        if (Holding || focus == PlayerFocus.Menu || (target == PressTarget.Space && focus == PlayerFocus.Button))
            return false;
        if (target == PressTarget.Video)
        {
            // Windows can deliver the second press before it recognizes DoubleTapped.
            // Do not allow a timer tick between the press and release to toggle playback.
            toggleAfter = null;
            SuppressTap = firstTouch;
            if (firstTouch) return false;
        }
        OriginalRate = rate;
        started = now;
        pressed = target;
        boostAllowed = canBoost && rate != 2;
        return true;
    }

    public InputCommand Tick(long now)
    {
        if (toggleAfter is { } deadline && now > deadline)
        {
            toggleAfter = null;
            return InputCommand.Toggle;
        }
        if (!Holding || !boostAllowed || boosting || now - started < 220) return InputCommand.Ignore;
        boosting = true;
        if (pressed == PressTarget.Video) SuppressTap = true;
        return InputCommand.Boost;
    }

    public InputCommand Release(PressTarget target) =>
        target == pressed ? End(false) : InputCommand.Ignore;

    public InputCommand Cancel()
    {
        toggleAfter = null;
        if (pressed == PressTarget.Video) SuppressTap = true;
        return End(true);
    }

    private InputCommand End(bool cancelled)
    {
        var wasSpace = pressed == PressTarget.Space;
        pressed = null;
        if (boosting)
        {
            boosting = false;
            return InputCommand.Restore;
        }
        return !cancelled && wasSpace ? InputCommand.Toggle : InputCommand.Ignore;
    }
}
